using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services.Payments;

internal sealed class PaymentReconciliationEvidenceService(Func<KhatoonDbContext> openDb,ILivePaymentAccess access,TimeProvider clock)
{
    private sealed record Work(bool Accepted,Guid? Id=null,Guid? AttemptId=null,Guid? MerchantVersion=null,string? Authority=null,OfflinePaymentTransport? Merchant=null);
    private DateTime Now()=>clock.GetUtcNow().UtcDateTime;
    private static Task<bool> IsAdmin(KhatoonDbContext db,long id,CancellationToken ct)=>id<=0?Task.FromResult(false):
        db.UserRoles.AnyAsync(x=>x.UserId==id&&db.Roles.Any(r=>r.Id==x.RoleId&&r.NormalizedName=="ADMINISTRATOR"),ct);
    private async Task<T> Transaction<T>(Func<KhatoonDbContext,Task<T>> body,CancellationToken ct)
    {
        await using var db=openDb();
        if(!access.Reconciliation||!access.Allows(db))throw new InvalidOperationException("Payment review execution boundary is not authorized.");
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await OrderSettingsService.LockAsync(db,ct);
        var result=await body(db);await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return result;
    }

    internal async Task<bool> ObserveAsync(long admin,Guid attemptId,Guid operation,CancellationToken ct=default)
    {
        if(admin<=0||attemptId==Guid.Empty||operation==Guid.Empty||!access.Reconciliation)return false;
        try
        {
            var work=await Transaction(async db=>
            {
                if(!await IsAdmin(db,admin,ct))return new Work(false);
                var existing=await db.PaymentInquiryEvidence.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==operation,ct);
                if(existing is not null)return new Work(existing.PaymentAttemptId==attemptId&&existing.AdministratorId==admin);
                var attempt=await db.PaymentAttempts.SingleOrDefaultAsync(x=>x.Id==attemptId&&x.Mode==(byte)ZarinpalMode.Live&&x.ApplicationOutcome==PaymentApplicationOutcome.ManualReview,ct);
                if(attempt is null||await db.PaymentReviewResolutions.AnyAsync(x=>x.PaymentAttemptId==attemptId,ct))return new Work(false);
                var now=Now();var merchant=access.Find(attempt.MerchantVersion);
                if(merchant?.Inquiry is null||!ZarinpalGateway.ValidAuthority(ZarinpalMode.Live,attempt.Authority)||
                   now<attempt.CreatedUtc||now>=attempt.CreatedUtc.AddMinutes(30))return new Work(false);
                var pending=await db.PaymentInquiryEvidence.SingleOrDefaultAsync(x=>x.PaymentAttemptId==attemptId&&x.State==PaymentInquiryState.Pending,ct);
                if(pending is not null)
                {
                    if(now<pending.DeadlineUtc)return new Work(false);
                    pending.Complete(new(),now);
                    await db.SaveChangesAsync(ct);
                }
                // Persisted rate budget covers refresh, duplicate and concurrent admin requests.
                if(await db.PaymentInquiryEvidence.AnyAsync(x=>x.PaymentAttemptId==attemptId&&x.RequestedUtc>now.AddSeconds(-30),ct)||
                   await db.PaymentInquiryEvidence.CountAsync(x=>x.PaymentAttemptId==attemptId&&x.RequestedUtc>now.AddHours(-24),ct)>=10)return new Work(false);
                db.PaymentInquiryEvidence.Add(PaymentInquiryEvidence.Claim(operation,attempt,admin,now));
                return new Work(true,operation,attempt.Id,merchant.MerchantVersion,attempt.Authority,merchant);
            },ct);
            if(work.Id is not Guid id)return work.Accepted;
            // Claim has committed. Inquiry is authenticated read-only POST;
            // never contact the reverse/refund endpoint or trust admin input.
            ZarinpalInquiryResult reply;
            try{reply=await work.Merchant!.Inquiry!(work.Authority,ct);}
            catch(OperationCanceledException){reply=new();}
            catch(HttpRequestException){reply=new();}
            catch(IOException){reply=new();}
            return await Transaction(async db=>
            {
                var evidence=await db.PaymentInquiryEvidence.SingleOrDefaultAsync(x=>x.Id==id,CancellationToken.None);
                var attempt=await db.PaymentAttempts.SingleOrDefaultAsync(x=>x.Id==work.AttemptId,CancellationToken.None);
                if(evidence is null||attempt is null||evidence.PaymentAttemptId!=attempt.Id||
                    evidence.MerchantVersion!=work.MerchantVersion||attempt.MerchantVersion!=work.MerchantVersion||
                    !string.Equals(attempt.Authority,work.Authority,StringComparison.Ordinal))return false;
                return evidence.Complete(reply,Now());
            },CancellationToken.None);
        }
        catch(DbUpdateException){return false;}
        catch(SqlException){return false;}
    }

    internal async Task<bool> ReleaseReversedAsync(long admin,Guid attemptId,Guid evidenceId,Guid operation,bool confirmed,CancellationToken ct=default)
    {
        if(!confirmed||admin<=0||attemptId==Guid.Empty||evidenceId==Guid.Empty||operation==Guid.Empty||!access.Reconciliation)return false;
        try
        {
            return await Transaction(async db=>
            {
                if(!await IsAdmin(db,admin,ct))return false;
                var prior=await db.PaymentReviewResolutions.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==operation,ct);
                if(prior is not null)return prior.AdministratorId==admin&&prior.PaymentAttemptId==attemptId&&prior.InquiryId==evidenceId;
                if(await db.PaymentReviewResolutions.AnyAsync(x=>x.PaymentAttemptId==attemptId,ct))return false;
                var p=await db.PaymentAttempts.SingleOrDefaultAsync(x=>x.Id==attemptId&&x.Mode==(byte)ZarinpalMode.Live&&x.ApplicationOutcome==PaymentApplicationOutcome.ManualReview,ct);
                if(p is null||!ZarinpalGateway.ValidAuthority(ZarinpalMode.Live,p.Authority)||access.Find(p.MerchantVersion) is null)return false;
                // Do not accept an older reversal if a newer inquiry is in flight
                // or reports something different. The only acceptable evidence is
                // the latest committed observation for this immutable attempt.
                var latest=await db.PaymentInquiryEvidence.AsNoTracking().Where(x=>x.PaymentAttemptId==p.Id)
                    .OrderByDescending(x=>x.RequestedUtc).ThenByDescending(x=>x.Id).FirstOrDefaultAsync(ct);
                var now=Now();
                if(latest is null||latest.Id!=evidenceId||latest.MerchantVersion!=p.MerchantVersion||latest.State!=PaymentInquiryState.Observed||
                   latest.Status!=ZarinpalInquiryStatus.Reversed||latest.CompletedUtc is not DateTime observed||
                   now<observed||now>=observed.AddMinutes(5)||now>=p.CreatedUtc.AddMinutes(30))return false;
                var order=await db.Orders.Include(x=>x.Items).SingleOrDefaultAsync(x=>x.Id==p.OrderId&&!x.IsRehearsal,ct);
                if(order is null||order.Status!=OrderStatus.Reserved||order.PaymentReference is not null||
                   await FrozenOrderPayable.ReadAsync(db,order,ct,access.Integrity)!=p.AmountIrr)return false;
                // This is a cancellation of a still-held reserve after a provider-
                // observed reversal; it does not initiate or attest a refund.
                if(!await new InventoryService(db).CompleteOrderReservationsAsync(order,false,now,ct))return false;
                order.Status=OrderStatus.Cancelled;order.ModifiedUtc=now;
                OrderHistoryWriter.Record(db,order,OrderStatus.Reserved,new OrderHistoryIdentity(OrderHistoryActor.Administrator,
                    admin.ToString(System.Globalization.CultureInfo.InvariantCulture),"بررسی پرداخت","لغو رزرو پس از مشاهده وضعیت REVERSED در پذیرنده؛ بدون درخواست بازپرداخت"),now);
                db.PaymentReviewResolutions.Add(PaymentReviewResolution.Create(operation,p,latest,admin,p.AmountIrr,now));
                return true;
            },ct);
        }
        catch(DbUpdateException){return false;}
        catch(SqlException){return false;}
    }
}

public sealed class LivePaymentReviewOperations(DbContextOptions<KhatoonDbContext> options,PaymentRuntime runtime)
{
    private PaymentReconciliationEvidenceService Service()=>new(()=>new KhatoonDbContext(options),runtime,TimeProvider.System);
    public bool Enabled=>runtime.Reconciliation;
    public Task<bool> ObserveAsync(long administrator,Guid attempt,Guid operation,CancellationToken ct)
        =>Service().ObserveAsync(administrator,attempt,operation,ct);
    public Task<bool> ReleaseAsync(long administrator,Guid attempt,Guid evidence,Guid operation,bool confirmed,CancellationToken ct)
        =>Service().ReleaseReversedAsync(administrator,attempt,evidence,operation,confirmed,ct);
}
