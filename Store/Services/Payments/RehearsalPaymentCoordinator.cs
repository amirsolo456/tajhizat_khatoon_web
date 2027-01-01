using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services.Payments;

internal enum CoordinatorOutcome { NotFound, Forbidden, Busy, Conflict, AuthorityReady, Rejected, Review, Applied }
internal sealed record CoordinatorResult(CoordinatorOutcome Outcome, Guid? AttemptId=null, string? Authority=null,ZarinpalMode Mode=ZarinpalMode.Live);

// Internal offline dependency: no default/live HTTP implementation or DI registration.
// The version is an identity of the exact transport+merchant configuration, not a secret.
internal sealed record OfflinePaymentTransport(Guid MerchantVersion,
    Func<long,string,CancellationToken,Task<ZarinpalRequestResult>> Request,
    Func<long,string?,CancellationToken,Task<ZarinpalVerifyResult>> Verify,
    Func<string?,CancellationToken,Task<ZarinpalInquiryResult>>? Inquiry=null,ZarinpalMode Mode=ZarinpalMode.Live);

// B2 rehearsal-only coordinator. Enforced on each database session before any write.
// No route or public checkout invokes this. Only named, disposable LocalDB is accepted.
internal sealed class RehearsalPaymentCoordinator(Func<KhatoonDbContext> openDb, OfflinePaymentTransport transport, TimeProvider time)
{
    private sealed record Work(CoordinatorResult Result,Guid? Token=null,long Amount=0,string? Number=null);
    private DateTime Now()=>time.GetUtcNow().UtcDateTime;
    private static CoordinatorResult Status(PaymentAttempt p)=>new(
        p.ApplicationOutcome==PaymentApplicationOutcome.Applied?CoordinatorOutcome.Applied:
        p.ApplicationOutcome==PaymentApplicationOutcome.ManualReview?CoordinatorOutcome.Review:
        p.State==PaymentAttemptState.AuthorityReady?CoordinatorOutcome.AuthorityReady:
        p.State==PaymentAttemptState.RequestRejected?CoordinatorOutcome.Rejected:
        p.State==PaymentAttemptState.RequestUnknown||p.State==PaymentAttemptState.ReconciliationRequired?CoordinatorOutcome.Review:
        CoordinatorOutcome.Busy,p.Id,p.ApplicationOutcome is null && p.State==PaymentAttemptState.AuthorityReady?p.Authority:null);

    private static bool IsDisposable(KhatoonDbContext db)
    {
        try
        {
            var c=new SqlConnectionStringBuilder(db.Database.GetConnectionString()??"");
            const string prefix="KhatoonPaymentChecks_";
            // Sentinel date cannot be a normal restore timestamp. This alternate
            // name lets the existing rehearsal lifecycle be exercised in CI.
            const string sentinel="KhatoonEquipmentDb_Upgrade_00000000_000000_";
            var generated=(c.InitialCatalog.StartsWith(prefix,StringComparison.Ordinal) &&
                Guid.TryParseExact(c.InitialCatalog[prefix.Length..],"N",out var id) && id!=Guid.Empty) ||
                (c.InitialCatalog.StartsWith(sentinel,StringComparison.Ordinal) &&
                 c.InitialCatalog.Length==sentinel.Length+8 &&
                 c.InitialCatalog[sentinel.Length..].All(ch=>ch is >= '0' and <= '9' or >= 'a' and <= 'f'));
            return c.DataSource.Equals(@"(localdb)\MSSQLLocalDB",StringComparison.OrdinalIgnoreCase) &&
                generated && c.IntegratedSecurity && c.AttachDBFilename.Length==0;
        }
        catch(ArgumentException){return false;}
    }

    private async Task<T> Transaction<T>(Func<KhatoonDbContext,Task<T>> body,CancellationToken ct)
    {
        await using var db=openDb();
        if(transport.MerchantVersion==Guid.Empty||!IsDisposable(db))
            throw new InvalidOperationException("Offline payment coordinator requires a uniquely named disposable LocalDB.");
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        // Same lock order as order placement, cancellation, expiry and inventory adjustment.
        // Never hold this transaction while contacting even a synthetic transport.
        await OrderSettingsService.LockAsync(db,ct);
        var result=await body(db);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return result;
    }

    private static Task<Order?> Owned(KhatoonDbContext db,long customerId,long orderId,CancellationToken ct)
        =>db.Orders.Include(o=>o.Items).SingleOrDefaultAsync(o=>o.Id==orderId&&o.CustomerId==customerId&&o.Customer.IsActive&&o.IsRehearsal,ct);
    private static Task<PaymentAttempt?> Attempt(KhatoonDbContext db,long orderId,CancellationToken ct)
        =>db.PaymentAttempts.SingleOrDefaultAsync(p=>p.OrderId==orderId,ct);
    private bool Bound(PaymentAttempt p)=>p.Mode==(byte)ZarinpalMode.Sandbox&&p.MerchantVersion==transport.MerchantVersion;
    private static bool Open(Order o,DateTime now)=>o.Status==OrderStatus.Reserved&&o.ExpiresUtc>now&&o.PaymentReference is null;
    private static bool InFlight(PaymentAttempt p)=>p.State is PaymentAttemptState.Requesting or PaymentAttemptState.Verifying;
    private static CoordinatorResult Quarantine(PaymentAttempt p,PaymentReviewReason reason,DateTime now)
    {
        if(p.ApplicationOutcome is null&&!InFlight(p))p.RecordReview(reason,now);
        return Status(p);
    }

    public async Task<CoordinatorResult> RequestAsync(long customerId,long orderId,Guid operationId,CancellationToken ct=default)
    {
        if(customerId<=0||orderId<=0||operationId==Guid.Empty)return new(CoordinatorOutcome.Forbidden);
        try
        {
            var work=await Transaction(async db=>
            {
                var o=await Owned(db,customerId,orderId,ct);
                if(o is null)return new Work(new(CoordinatorOutcome.NotFound));
                var p=await Attempt(db,orderId,ct);var now=Now();
                if(p is null)
                {
                    if(!Open(o,now)||!ZarinpalGateway.ValidAmount(o.TotalIrr))
                        return new Work(new(CoordinatorOutcome.Conflict));
                    // A valid held reservation is required before requesting a payment.
                    if(!await new InventoryService(db).ValidateOrderReservationsAsync(o,ct))
                        return new Work(new(CoordinatorOutcome.Conflict));
                    if(await db.PaymentAttempts.AnyAsync(x=>x.Id==operationId,ct))
                        return new Work(new(CoordinatorOutcome.Conflict));
                    p=PaymentAttempt.CreateBoundRehearsal(o,customerId,operationId,transport.MerchantVersion,now);
                    db.PaymentAttempts.Add(p);
                }
                else
                {
                    if(p.ApplicationOutcome is not null)return new Work(Status(p));
                    p.RecoverExpiredLease(now);
                    if(!Bound(p))return new Work(Quarantine(p,PaymentReviewReason.MerchantBinding,now));
                    if(p.AmountIrr!=o.TotalIrr)return new Work(Quarantine(p,PaymentReviewReason.AmountMismatch,now));
                    if(p.State==PaymentAttemptState.RequestUnknown)return new Work(Quarantine(p,PaymentReviewReason.RequestUncertain,now));
                    if(!Open(o,now)&&p.State!=PaymentAttemptState.ReceiptVerified)
                        return new Work(Quarantine(p,PaymentReviewReason.LateOrInactiveOrder,now));
                    if(p.State is PaymentAttemptState.Created or PaymentAttemptState.AuthorityReady)
                    {
                        if(!await new InventoryService(db).ValidateOrderReservationsAsync(o,ct))
                            return new Work(Quarantine(p,PaymentReviewReason.InvalidReservation,now));
                    }
                    if(p.State!=PaymentAttemptState.Created)return new Work(Status(p));
                }
                var token=p.BeginRequest(now);
                return new Work(Status(p),token,p.AmountIrr,o.Number);
            },ct);
            if(work.Token is not Guid token)return work.Result;
            // Lease is already durable. Never blindly retry the request after any exception.
            ZarinpalRequestResult reply;
            try{reply=await transport.Request(work.Amount,work.Number!,ct);}
            catch(OperationCanceledException){reply=new(ZarinpalRequestState.Indeterminate);}
            catch(HttpRequestException){reply=new(ZarinpalRequestState.Indeterminate);}
            catch(IOException){reply=new(ZarinpalRequestState.Indeterminate);}
            return await Transaction(async db=>
            {
                var p=await Attempt(db,orderId,CancellationToken.None);
                if(p is null||p.Id!=work.Result.AttemptId||!Bound(p))return new CoordinatorResult(CoordinatorOutcome.Conflict);
                var o=await db.Orders.Include(x=>x.Customer).SingleAsync(x=>x.Id==orderId,CancellationToken.None);var now=Now();
                if(reply.Authority is not null&&await db.PaymentAttempts.AnyAsync(x=>x.Id!=p.Id&&x.Mode==p.Mode&&x.Authority==reply.Authority))
                {
                    if(p.CompleteRequest(token,new(ZarinpalRequestState.Indeterminate),now))
                        return Quarantine(p,PaymentReviewReason.DuplicateAuthority,now);
                }
                else if(p.CompleteRequest(token,reply,now))
                {
                    if(p.State==PaymentAttemptState.RequestUnknown)return Quarantine(p,PaymentReviewReason.RequestUncertain,now);
                    if(p.State==PaymentAttemptState.AuthorityReady)
                    {
                        if(!o.IsRehearsal||!o.Customer.IsActive||!Open(o,now))return Quarantine(p,PaymentReviewReason.LateOrInactiveOrder,now);
                        if(p.AmountIrr!=o.TotalIrr)return Quarantine(p,PaymentReviewReason.AmountMismatch,now);
                    }
                    return Status(p);
                }
                if(p.LeaseToken==token&&p.RecoverExpiredLease(now)&&p.State==PaymentAttemptState.RequestUnknown)
                    return Quarantine(p,PaymentReviewReason.RequestUncertain,now);
                return Status(p);
            },CancellationToken.None);
        }
        catch(DbUpdateException){return new(CoordinatorOutcome.Conflict);}
        catch(SqlException){return new(CoordinatorOutcome.Conflict);}
    }

    public async Task<CoordinatorResult> VerifyAsync(long customerId,long orderId,string authority,CancellationToken ct=default)
    {
        if(customerId<=0||orderId<=0||!ZarinpalGateway.ValidAuthority(ZarinpalMode.Sandbox,authority))
            return new(CoordinatorOutcome.Forbidden);
        try
        {
            var work=await Transaction(async db=>
            {
                var o=await Owned(db,customerId,orderId,ct);
                if(o is null)return new Work(new(CoordinatorOutcome.NotFound));
                var p=await Attempt(db,orderId,ct);var now=Now();
                if(p is null||!string.Equals(p.Authority,authority,StringComparison.Ordinal))
                    return new Work(new(CoordinatorOutcome.NotFound));
                if(p.ApplicationOutcome is not null)return new Work(Status(p));
                p.RecoverExpiredLease(now);
                if(!Bound(p))return new Work(Quarantine(p,PaymentReviewReason.MerchantBinding,now));
                if(p.AmountIrr!=o.TotalIrr)return new Work(Quarantine(p,PaymentReviewReason.AmountMismatch,now));
                if(p.State==PaymentAttemptState.ReconciliationRequired)
                    return new Work(Quarantine(p,PaymentReviewReason.AlreadyVerified,now));
                if(p.State==PaymentAttemptState.ReceiptVerified)
                    return new Work(Status(p)); // Receipt already durable; no provider call again.
                if(p.State is not (PaymentAttemptState.AuthorityReady or PaymentAttemptState.VerifyUnknown))
                    return new Work(Status(p));
                var token=p.BeginVerify(now);
                return new Work(Status(p),token,p.AmountIrr);
            },ct);
            if(work.Result.AttemptId is not Guid attemptId)return work.Result;
            if(work.Token is Guid token)
            {
                ZarinpalVerifyResult reply;
                try{reply=await transport.Verify(work.Amount,authority,ct);}
                catch(OperationCanceledException){reply=new(ZarinpalVerifyState.Indeterminate);}
                catch(HttpRequestException){reply=new(ZarinpalVerifyState.Indeterminate);}
                catch(IOException){reply=new(ZarinpalVerifyState.Indeterminate);}
                var recorded=await Transaction(async db=>
                {
                    var p=await Attempt(db,orderId,CancellationToken.None);
                    if(p is null||p.Id!=attemptId||!Bound(p))return new CoordinatorResult(CoordinatorOutcome.Conflict);
                    var now=Now();
                    if(reply.Reference is >0&&await db.PaymentAttempts.AnyAsync(x=>x.Id!=p.Id&&x.Mode==p.Mode&&x.Reference==reply.Reference))
                    {
                        if(p.CompleteVerify(token,authority,new(ZarinpalVerifyState.Indeterminate),now))
                            return Quarantine(p,PaymentReviewReason.DuplicateReference,now);
                    }
                    else if(p.CompleteVerify(token,authority,reply,now))
                    {
                        if(p.State==PaymentAttemptState.ReconciliationRequired)return Quarantine(p,PaymentReviewReason.AlreadyVerified,now);
                        if(p.State==PaymentAttemptState.VerifyUnknown&&reply.ProviderCode is 100 or 101)
                            return Quarantine(p,PaymentReviewReason.InvalidProviderEvidence,now);
                        return Status(p);
                    }
                    if(p.LeaseToken==token&&p.RecoverExpiredLease(now)&&reply.ProviderCode is 100 or 101)
                        return Quarantine(p,PaymentReviewReason.StaleProviderEvidence,now);
                    return Status(p);
                },CancellationToken.None);
                if(recorded.Outcome!=CoordinatorOutcome.Busy)return recorded;
            }
            // Receipt and order consequence are separate short transactions. A crash
            // between them is replayable without contacting the provider again.
            return await ApplyReceiptAsync(customerId,orderId,attemptId,authority,CancellationToken.None);
        }
        catch(DbUpdateException){return new(CoordinatorOutcome.Conflict);}
        catch(SqlException){return new(CoordinatorOutcome.Conflict);}
    }

    private Task<CoordinatorResult> ApplyReceiptAsync(long customerId,long orderId,Guid id,string authority,CancellationToken ct)
        =>Transaction(async db=>
        {
            // A previously authenticated owner claim may outlive account activation.
            // Retain a receipt for review if account/order eligibility changed.
            var o=await db.Orders.Include(x=>x.Items).Include(x=>x.Customer)
                .SingleOrDefaultAsync(x=>x.Id==orderId&&x.CustomerId==customerId,ct);
            var p=await Attempt(db,orderId,ct);var now=Now();
            if(o is null||p is null||p.Id!=id||!string.Equals(p.Authority,authority,StringComparison.Ordinal))
                return new CoordinatorResult(CoordinatorOutcome.NotFound);
            if(p.ApplicationOutcome is not null)return Status(p);
            if(!Bound(p))return Quarantine(p,PaymentReviewReason.MerchantBinding,now);
            if(p.State!=PaymentAttemptState.ReceiptVerified||p.Reference is not long reference)return Status(p);
            if(!o.IsRehearsal||!o.Customer.IsActive||!Open(o,now))return Quarantine(p,PaymentReviewReason.LateOrInactiveOrder,now);
            if(o.TotalIrr!=p.AmountIrr)return Quarantine(p,PaymentReviewReason.AmountMismatch,now);
            string receipt="ZP-SANDBOX|"+reference.ToString(CultureInfo.InvariantCulture);
            if(await db.Orders.AnyAsync(x=>x.Id!=o.Id&&x.PaymentReference==receipt,ct))
                return Quarantine(p,PaymentReviewReason.DuplicateReference,now);
            if(!await new InventoryService(db).CompleteOrderReservationsAsync(o,true,now,ct))
                return Quarantine(p,PaymentReviewReason.InvalidReservation,now);
            var previous=o.Status;
            o.Status=OrderStatus.Paid;o.PaymentReference=receipt;o.ModifiedUtc=now;
            OrderHistoryWriter.Record(db,o,previous,OrderHistoryIdentity.VerifiedRehearsal(),now);
            p.RecordApplication(now);
            return Status(p);
        },ct);
}
