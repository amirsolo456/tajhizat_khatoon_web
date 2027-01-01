using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services.Payments;

// These flags are internal fixture controls, NOT public app configuration.
// Normal Store has no DI or route registration. Production is hard blocked.
internal sealed record DormantPaymentGate(bool Initiation=false,bool Reconciliation=false);
internal sealed class OfflineMerchantRegistry(Guid current,IEnumerable<OfflinePaymentTransport> transports)
{
    private readonly Dictionary<Guid,OfflinePaymentTransport> known=transports.ToDictionary(x=>x.MerchantVersion);
    internal OfflinePaymentTransport? Current=>Find(current);
    internal OfflinePaymentTransport? Find(Guid? version)=>version is Guid v&&v!=Guid.Empty?known.GetValueOrDefault(v):null;
}
internal sealed record PrivatePaymentReceipt(string Number,OrderStatus Status,long GoodsIrr,long DeliveryIrr,long PayableIrr,bool Verified);
internal sealed record ReviewQueueEntry(Guid AttemptId,string Number,PaymentReviewReason? Reason,DateTime UpdatedUtc);

internal sealed class DormantLivePaymentCoordinator(Func<KhatoonDbContext> openDb,ILivePaymentAccess access,TimeProvider time)
{
    internal DormantLivePaymentCoordinator(Func<KhatoonDbContext> openDb,OfflineMerchantRegistry merchants,DormantPaymentGate gate,
        IWebHostEnvironment environment,TimeProvider time):this(openDb,new FixturePaymentAccess(merchants,gate,environment),time) { }
    private sealed record Work(CoordinatorResult Result,long OrderId=0,Guid? Lease=null,long Amount=0,string? Number=null,OfflinePaymentTransport? Merchant=null);
    private DateTime Now()=>time.GetUtcNow().UtcDateTime;
    private static CoordinatorResult Status(PaymentAttempt p)=>new(
        p.ApplicationOutcome==PaymentApplicationOutcome.Applied?CoordinatorOutcome.Applied:
        p.ApplicationOutcome==PaymentApplicationOutcome.ManualReview?CoordinatorOutcome.Review:
        p.State==PaymentAttemptState.AuthorityReady?CoordinatorOutcome.AuthorityReady:
        p.State==PaymentAttemptState.RequestRejected?CoordinatorOutcome.Rejected:
        p.State==PaymentAttemptState.RequestUnknown||p.State==PaymentAttemptState.ReconciliationRequired?CoordinatorOutcome.Review:
        CoordinatorOutcome.Busy,p.Id,p.ApplicationOutcome is null&&p.State==PaymentAttemptState.AuthorityReady?p.Authority:null,(ZarinpalMode)p.Mode);
    private async Task<T> Transaction<T>(Func<KhatoonDbContext,Task<T>> body,CancellationToken ct)
    {
        await using var db=openDb();
        if(!access.Allows(db))throw new InvalidOperationException("Payment execution boundary is not authorized.");
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await OrderSettingsService.LockAsync(db,ct);
        var result=await body(db);await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return result;
    }
    private static bool Open(Order o,DateTime now)=>!o.IsRehearsal&&o.Status==OrderStatus.Reserved&&o.ExpiresUtc>now&&o.PaymentReference is null;
    private static bool InFlight(PaymentAttempt p)=>p.State is PaymentAttemptState.Requesting or PaymentAttemptState.Verifying;
    private static CoordinatorResult Quarantine(PaymentAttempt p,PaymentReviewReason reason,DateTime now)
    {
        if(p.ApplicationOutcome is null&&!InFlight(p))p.RecordReview(reason,now);
        return Status(p);
    }
    private static Task<PaymentAttempt?> Attempt(KhatoonDbContext db,long orderId,CancellationToken ct)
        =>db.PaymentAttempts.SingleOrDefaultAsync(p=>p.OrderId==orderId&&(p.Mode==2||p.Mode==3),ct);
    private static bool Number(string? number)=>number is {Length:35}&&number.StartsWith("KH-",StringComparison.Ordinal)&&
        number.Skip(3).All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
    internal async Task<CoordinatorResult> StartAsync(long customerId,string? number,CancellationToken ct=default)
    {
        if(!access.Initiation||customerId<=0||!Number(number))return new(CoordinatorOutcome.Forbidden);
        try
        {
            var work=await Transaction(async db=>
            {
                var o=await db.Orders.Include(o=>o.Items).SingleOrDefaultAsync(o=>o.Number==number&&o.CustomerId==customerId&&o.Customer.IsActive&&!o.IsRehearsal,ct);
                if(o is null)return new Work(new(CoordinatorOutcome.NotFound));
                var p=await Attempt(db,o.Id,ct);var now=Now();
                var snapshot=await db.OrderDeliverySnapshots.AsNoTracking().SingleOrDefaultAsync(x=>x.OrderId==o.Id,ct);
                if(!access.AllowsOrder(customerId,o,snapshot))return new Work(new(CoordinatorOutcome.Forbidden));
                var amount=await FrozenOrderPayable.VerifiedAmountAsync(db,o,snapshot,ct,access.Integrity);
                var merchant=p is null?access.Current:access.Find(p.MerchantVersion);
                if(p is null)
                {
                    if(!Open(o,now)||amount is null||merchant is null||merchant.Mode==ZarinpalMode.ZibalLive&&!ZibalGateway.ValidAmount(amount.Value)||!await new InventoryService(db).ValidateOrderReservationsAsync(o,ct))
                        return new Work(new(CoordinatorOutcome.Conflict));
                    p=PaymentAttempt.CreateBoundLive(o,snapshot,customerId,Guid.NewGuid(),merchant.MerchantVersion,now,merchant.Mode);
                    db.PaymentAttempts.Add(p);
                }
                else
                {
                    if(p.ApplicationOutcome is not null)
                        return new Work(p.ApplicationOutcome==PaymentApplicationOutcome.Applied&&access.Integrity is {} settled&&
                            (amount!=p.AmountIrr||snapshot is null||!settled.VerifyReceipt(p,snapshot.ApprovalDigest))?
                            new(CoordinatorOutcome.Review,p.Id):Status(p));
                    p.RecoverExpiredLease(now);
                    if(merchant is null||(byte)merchant.Mode!=p.Mode)return new Work(Quarantine(p,PaymentReviewReason.MerchantBinding,now));
                    if(amount!=p.AmountIrr)return new Work(Quarantine(p,PaymentReviewReason.AmountMismatch,now));
                    if(access.Integrity is {} integrity&&p.Authority is not null&&(snapshot is null||!integrity.VerifyRequest(p,snapshot.ApprovalDigest)))
                        return new Work(Quarantine(p,PaymentReviewReason.InvalidProviderEvidence,now));
                    if(p.State==PaymentAttemptState.RequestUnknown)return new Work(Quarantine(p,PaymentReviewReason.RequestUncertain,now));
                    if(!Open(o,now)&&p.State!=PaymentAttemptState.ReceiptVerified)return new Work(Quarantine(p,PaymentReviewReason.LateOrInactiveOrder,now));
                    if(p.State is PaymentAttemptState.Created or PaymentAttemptState.AuthorityReady)
                        if(!await new InventoryService(db).ValidateOrderReservationsAsync(o,ct))return new Work(Quarantine(p,PaymentReviewReason.InvalidReservation,now));
                    if(p.State!=PaymentAttemptState.Created)return new Work(Status(p));
                }
                var lease=p.BeginLiveRequest(now);
                return new Work(Status(p),o.Id,lease,p.AmountIrr,o.Number,merchant);
            },ct);
            if(work.Lease is not Guid lease)return work.Result;
            ZarinpalRequestResult reply;
            try{reply=await work.Merchant!.Request(work.Amount,work.Number!,ct);}
            catch(OperationCanceledException){reply=new(ZarinpalRequestState.Indeterminate);}
            catch(HttpRequestException){reply=new(ZarinpalRequestState.Indeterminate);}
            catch(IOException){reply=new(ZarinpalRequestState.Indeterminate);}
            return await Transaction(async db=>
            {
                var p=await Attempt(db,work.OrderId,CancellationToken.None);
                if(p is null||p.Id!=work.Result.AttemptId||p.MerchantVersion!=work.Merchant!.MerchantVersion||p.Mode!=(byte)work.Merchant.Mode)return new CoordinatorResult(CoordinatorOutcome.Conflict);
                var o=await db.Orders.Include(x=>x.Customer).SingleAsync(x=>x.Id==work.OrderId);var now=Now();
                if(reply.Authority is not null&&await db.PaymentAttempts.AnyAsync(x=>x.Id!=p.Id&&x.Mode==p.Mode&&x.Authority==reply.Authority))
                {
                    if(p.CompleteRequest(lease,new(ZarinpalRequestState.Indeterminate),now))return Quarantine(p,PaymentReviewReason.DuplicateAuthority,now);
                }
                else if(p.CompleteRequest(lease,reply,now))
                {
                    if(p.State==PaymentAttemptState.RequestUnknown)return Quarantine(p,PaymentReviewReason.RequestUncertain,now);
                    if(p.State==PaymentAttemptState.AuthorityReady)
                    {
                        if(!o.Customer.IsActive||!Open(o,now))return Quarantine(p,PaymentReviewReason.LateOrInactiveOrder,now);
                        var snapshot=await db.OrderDeliverySnapshots.AsNoTracking().SingleOrDefaultAsync(x=>x.OrderId==o.Id,CancellationToken.None);
                        if(await FrozenOrderPayable.VerifiedAmountAsync(db,o,snapshot,CancellationToken.None,access.Integrity)!=p.AmountIrr||p.AmountIrr!=work.Amount)
                            return Quarantine(p,PaymentReviewReason.AmountMismatch,now);
                        if(access.Integrity is {} integrity)
                        {
                            if(snapshot is null)return Quarantine(p,PaymentReviewReason.InvalidProviderEvidence,now);
                            p.SealRequest(integrity,snapshot.ApprovalDigest,reply);
                        }
                    }
                    return Status(p);
                }
                if(p.LeaseToken==lease&&p.RecoverExpiredLease(now)&&p.State==PaymentAttemptState.RequestUnknown)return Quarantine(p,PaymentReviewReason.RequestUncertain,now);
                return Status(p);
            },CancellationToken.None);
        }
        catch(DbUpdateException){return new(CoordinatorOutcome.Conflict);}
        catch(SqlException){return new(CoordinatorOutcome.Conflict);}
    }

    // Callback resolves only the persisted authority; no ownership cookie, amount,
    // order id, merchant, or receipt data supplied by the browser can influence it.
    internal async Task<CoordinatorResult> ReconcileAsync(string? authority,CancellationToken ct=default,ZarinpalMode mode=ZarinpalMode.Live)
    {
        if(mode is not (ZarinpalMode.Live or ZarinpalMode.ZibalLive)||!access.Reconciliation||!ZarinpalGateway.ValidAuthority(mode,authority))return new(CoordinatorOutcome.Forbidden);
        try
        {
            var work=await Transaction(async db=>
            {
                var p=await db.PaymentAttempts.SingleOrDefaultAsync(x=>x.Mode==(byte)mode&&x.Authority==authority,ct);
                if(p is null||!string.Equals(p.Authority,authority,StringComparison.Ordinal))return new Work(new(CoordinatorOutcome.NotFound));
                var o=await db.Orders.SingleAsync(x=>x.Id==p.OrderId,ct);var now=Now();
                if(p.ApplicationOutcome is not null)
                {
                    if(p.ApplicationOutcome==PaymentApplicationOutcome.Applied&&access.Integrity is {} settled)
                    {
                        var frozen=await db.OrderDeliverySnapshots.AsNoTracking().SingleOrDefaultAsync(x=>x.OrderId==o.Id,ct);
                        if(frozen is null||await FrozenOrderPayable.VerifiedAmountAsync(db,o,frozen,ct,settled)!=p.AmountIrr||
                            !settled.VerifyReceipt(p,frozen.ApprovalDigest))return new Work(new(CoordinatorOutcome.Review,p.Id),o.Id);
                    }
                    return new Work(Status(p),o.Id);
                }
                p.RecoverExpiredLease(now);
                var merchant=access.Find(p.MerchantVersion);
                if(merchant is null||(byte)merchant.Mode!=p.Mode)return new Work(Quarantine(p,PaymentReviewReason.MerchantBinding,now),o.Id);
                var snapshot=await db.OrderDeliverySnapshots.AsNoTracking().SingleOrDefaultAsync(x=>x.OrderId==o.Id,ct);
                if(await FrozenOrderPayable.VerifiedAmountAsync(db,o,snapshot,ct,access.Integrity)!=p.AmountIrr)return new Work(Quarantine(p,PaymentReviewReason.AmountMismatch,now),o.Id);
                if(access.Integrity is {} integrity&&(snapshot is null||!integrity.VerifyRequest(p,snapshot.ApprovalDigest)))
                    return new Work(Quarantine(p,PaymentReviewReason.InvalidProviderEvidence,now),o.Id);
                if(p.State==PaymentAttemptState.ReconciliationRequired)return new Work(Quarantine(p,PaymentReviewReason.AlreadyVerified,now),o.Id);
                if(p.State==PaymentAttemptState.ReceiptVerified||p.State is not (PaymentAttemptState.AuthorityReady or PaymentAttemptState.VerifyUnknown))
                    return new Work(Status(p),o.Id);
                if(p.VerificationClaims>=PaymentAttempt.MaximumLiveVerificationClaims)return new Work(Quarantine(p,PaymentReviewReason.RetryExhausted,now),o.Id);
                if(p.NextVerifyUtc is DateTime next&&now<next)return new Work(Status(p),o.Id);
                var lease=p.BeginLiveVerify(now);
                return new Work(Status(p),o.Id,lease,p.AmountIrr,Merchant:merchant);
            },ct);
            if(work.Result.AttemptId is not Guid id)return work.Result;
            if(work.Lease is Guid lease)
            {
                ZarinpalVerifyResult reply;
                try{reply=await work.Merchant!.Verify(work.Amount,authority,ct);}
                catch(OperationCanceledException){reply=new(ZarinpalVerifyState.Indeterminate);}
                catch(HttpRequestException){reply=new(ZarinpalVerifyState.Indeterminate);}
                catch(IOException){reply=new(ZarinpalVerifyState.Indeterminate);}
                var recorded=await Transaction(async db=>
                {
                    var p=await Attempt(db,work.OrderId,CancellationToken.None);
                    if(p is null||p.Id!=id||p.MerchantVersion!=work.Merchant!.MerchantVersion||p.Mode!=(byte)work.Merchant.Mode)return new CoordinatorResult(CoordinatorOutcome.Conflict);
                    var now=Now();
                    if(reply.Reference is >0&&await db.PaymentAttempts.AnyAsync(x=>x.Id!=p.Id&&x.Mode==p.Mode&&x.Reference==reply.Reference))
                    {
                        if(p.CompleteVerify(lease,authority!,new(ZarinpalVerifyState.Indeterminate),now))return Quarantine(p,PaymentReviewReason.DuplicateReference,now);
                    }
                    else if(p.CompleteVerify(lease,authority!,reply,now))
                    {
                        if(p.State==PaymentAttemptState.ReceiptVerified&&access.Integrity is {} integrity)
                        {
                            var order=await db.Orders.AsNoTracking().SingleAsync(x=>x.Id==work.OrderId,CancellationToken.None);
                            var snapshot=await db.OrderDeliverySnapshots.AsNoTracking().SingleOrDefaultAsync(x=>x.OrderId==order.Id,CancellationToken.None);
                            if(snapshot is null||await FrozenOrderPayable.VerifiedAmountAsync(db,order,snapshot,CancellationToken.None,integrity)!=p.AmountIrr||
                               work.Amount!=p.AmountIrr||!integrity.VerifyRequest(p,snapshot.ApprovalDigest))
                                return Quarantine(p,PaymentReviewReason.AmountMismatch,now);
                            p.SealVerifiedReceipt(integrity,snapshot.ApprovalDigest,reply);
                        }
                        if(p.State==PaymentAttemptState.ReconciliationRequired)return Quarantine(p,PaymentReviewReason.AlreadyVerified,now);
                        if(p.State==PaymentAttemptState.VerifyUnknown&&(reply.ProviderCode==100||reply.ProviderCode==(p.Mode==3?201:101)))return Quarantine(p,PaymentReviewReason.InvalidProviderEvidence,now);
                        if(p.State==PaymentAttemptState.VerifyUnknown&&p.VerificationClaims>=PaymentAttempt.MaximumLiveVerificationClaims)
                            return Quarantine(p,PaymentReviewReason.RetryExhausted,now);
                        return Status(p);
                    }
                    if(p.LeaseToken==lease&&p.RecoverExpiredLease(now)&&(reply.ProviderCode==100||reply.ProviderCode==(p.Mode==3?201:101)))
                        return Quarantine(p,PaymentReviewReason.StaleProviderEvidence,now);
                    return Status(p);
                },CancellationToken.None);
                if(recorded.Outcome!=CoordinatorOutcome.Busy)return recorded;
            }
            return await ApplyAsync(work.OrderId,id,authority!,CancellationToken.None);
        }
        catch(DbUpdateException){return new(CoordinatorOutcome.Conflict);}
        catch(SqlException){return new(CoordinatorOutcome.Conflict);}
    }

    private Task<CoordinatorResult> ApplyAsync(long orderId,Guid attemptId,string authority,CancellationToken ct)
        =>Transaction(async db=>
        {
            var o=await db.Orders.Include(x=>x.Items).Include(x=>x.Customer).SingleOrDefaultAsync(x=>x.Id==orderId&&!x.IsRehearsal,ct);
            var p=await Attempt(db,orderId,ct);var now=Now();
            if(o is null||p is null||p.Id!=attemptId||!string.Equals(p.Authority,authority,StringComparison.Ordinal))return new CoordinatorResult(CoordinatorOutcome.NotFound);
            if(p.ApplicationOutcome is not null)
            {
                if(p.ApplicationOutcome==PaymentApplicationOutcome.Applied&&access.Integrity is {} settled)
                {
                    var frozen=await db.OrderDeliverySnapshots.AsNoTracking().SingleOrDefaultAsync(x=>x.OrderId==o.Id,ct);
                    if(frozen is null||await FrozenOrderPayable.VerifiedAmountAsync(db,o,frozen,ct,settled)!=p.AmountIrr||
                        !settled.VerifyReceipt(p,frozen.ApprovalDigest))return new(CoordinatorOutcome.Review,p.Id);
                }
                return Status(p);
            }
            if(access.Find(p.MerchantVersion) is not {} binding||(byte)binding.Mode!=p.Mode)return Quarantine(p,PaymentReviewReason.MerchantBinding,now);
            if(p.State!=PaymentAttemptState.ReceiptVerified||p.Reference is not long reference)return Status(p);
            if(!o.Customer.IsActive||!Open(o,now))return Quarantine(p,PaymentReviewReason.LateOrInactiveOrder,now);
            var snapshot=await db.OrderDeliverySnapshots.AsNoTracking().SingleOrDefaultAsync(x=>x.OrderId==o.Id,ct);
            if(await FrozenOrderPayable.VerifiedAmountAsync(db,o,snapshot,ct,access.Integrity)!=p.AmountIrr)return Quarantine(p,PaymentReviewReason.AmountMismatch,now);
            if(access.Integrity is {} integrity&&(snapshot is null||!integrity.VerifyReceipt(p,snapshot.ApprovalDigest)))
                return Quarantine(p,PaymentReviewReason.InvalidProviderEvidence,now);
            string receipt=(p.Mode==3?"ZB-LIVE|":"ZP-LIVE|")+reference.ToString(CultureInfo.InvariantCulture);
            if(await db.Orders.AnyAsync(x=>x.Id!=o.Id&&x.PaymentReference==receipt,ct))return Quarantine(p,PaymentReviewReason.DuplicateReference,now);
            if(!await new InventoryService(db).CompleteOrderReservationsAsync(o,true,now,ct))return Quarantine(p,PaymentReviewReason.InvalidReservation,now);
            var previous=o.Status;o.Status=OrderStatus.Paid;o.PaymentReference=receipt;o.ModifiedUtc=now;
            OrderHistoryWriter.Record(db,o,previous,OrderHistoryIdentity.VerifiedGateway(),now);
            p.RecordApplication(now);return Status(p);
        },ct);

    internal Task<PrivatePaymentReceipt?> ReceiptAsync(long customerId,string? number,CancellationToken ct=default)
    {
        if(customerId<=0||!Number(number))return Task.FromResult<PrivatePaymentReceipt?>(null);
        return Transaction<PrivatePaymentReceipt?>(async db=>
        {
            var o=await db.Orders.AsNoTracking().SingleOrDefaultAsync(x=>x.Number==number&&x.CustomerId==customerId&&x.Customer.IsActive&&!x.IsRehearsal,ct);
            if(o is null)return null;
            var s=await db.OrderDeliverySnapshots.AsNoTracking().SingleOrDefaultAsync(x=>x.OrderId==o.Id,ct);
            if(s is null||await FrozenOrderPayable.VerifiedAmountAsync(db,o,s,ct,access.Integrity) is not long amount)return null;
            var p=await Attempt(db,o.Id,ct);
            bool verified=o.Status==OrderStatus.Paid&&p?.ApplicationOutcome==PaymentApplicationOutcome.Applied&&
                p.State==PaymentAttemptState.ReceiptVerified&&p.AmountIrr==amount&&p.Reference is long reference&&
                (access.Integrity is null||access.Integrity.VerifyReceipt(p,s.ApprovalDigest))&&
                o.PaymentReference==(p.Mode==3?"ZB-LIVE|":"ZP-LIVE|")+reference.ToString(CultureInfo.InvariantCulture);
            return new(o.Number,o.Status,s.GoodsIrr,s.DeliveryFeeIrr,amount,verified);
        },ct);
    }

    // Never release a reservation that might correspond to accepted funds.
    // Review entries are surfaced independently of the initiation kill switch.
    internal Task<int> SweepExpiredAsync(CancellationToken ct=default)
        =>Transaction(async db=>
        {
            var now=Now();var orders=await db.Orders.Include(x=>x.Items).Where(x=>!x.IsRehearsal&&x.Status==OrderStatus.Reserved&&x.ExpiresUtc<=now)
                .Where(x=>!db.PaymentAttempts.Any(p=>p.OrderId==x.Id&&p.ApplicationOutcome==PaymentApplicationOutcome.ManualReview))
                .OrderBy(x=>x.ExpiresUtc).ThenBy(x=>x.Id).Take(100).ToListAsync(ct);
            int changed=0;
            foreach(var o in orders)
            {
                if(await db.PaymentAttempts.AnyAsync(x=>x.OrderId==o.Id&&x.Mode!=2&&x.Mode!=3,ct))continue;
                var p=await Attempt(db,o.Id,ct);
                if(p is not null)
                {
                    p.RecoverExpiredLease(now);
                    if(p.State is not (PaymentAttemptState.Created or PaymentAttemptState.RequestRejected)||p.ApplicationOutcome is not null)
                    {
                        if(p.ApplicationOutcome is null&&!InFlight(p)){Quarantine(p,PaymentReviewReason.ReservationExpired,now);changed++;}
                        continue;
                    }
                }
                if(!await new InventoryService(db).CompleteOrderReservationsAsync(o,false,now,ct))continue;
                o.Status=OrderStatus.Expired;o.ModifiedUtc=now;
                OrderHistoryWriter.Record(db,o,OrderStatus.Reserved,OrderHistoryIdentity.System("مهلت رزرو بدون پرداخت به پایان رسید."),now);
                changed++;
                // Flush within the same transaction so subsequent allocations read the current DB state.
                await db.SaveChangesAsync(ct);
            }
            return changed;
        },ct);

    internal Task<bool> CancelOwnedAsync(long customerId,string? number,CancellationToken ct=default)
        =>Transaction(async db=>
        {
            if(customerId<=0||!Number(number))return false;
            var o=await db.Orders.Include(x=>x.Items).SingleOrDefaultAsync(x=>x.Number==number&&x.CustomerId==customerId&&x.Customer.IsActive&&!x.IsRehearsal,ct);
            if(o is null)return false;
            if(o.Status==OrderStatus.Cancelled)return true;
            if(o.Status!=OrderStatus.Reserved)return false;
            if(await db.PaymentAttempts.AnyAsync(x=>x.OrderId==o.Id&&x.Mode!=2&&x.Mode!=3,ct))return false;
            var now=Now();var p=await Attempt(db,o.Id,ct);
            if(p is not null)
            {
                p.RecoverExpiredLease(now);
                if(p.ApplicationOutcome is not null||p.State is not (PaymentAttemptState.Created or PaymentAttemptState.RequestRejected))
                    return false;
            }
            if(!await new InventoryService(db).CompleteOrderReservationsAsync(o,false,now,ct))return false;
            o.Status=OrderStatus.Cancelled;o.ModifiedUtc=now;
            OrderHistoryWriter.Record(db,o,OrderStatus.Reserved,OrderHistoryIdentity.Customer(customerId,"لغو رزرو بدون پرداخت"),now);
            return true;
        },ct);

    // Bounded worker only retries durable verification work, not new requests.
    internal async Task ReconcileDueAsync(CancellationToken ct)
    {
        if(!access.Reconciliation)return;
        var due=await Transaction(async db=>
        {
            var now=Now();
            return await db.PaymentAttempts.AsNoTracking().Where(p=>(p.Mode==2||p.Mode==3)&&p.ApplicationOutcome==null&&p.Authority!=null&&
                (p.State==PaymentAttemptState.ReceiptVerified||p.State==PaymentAttemptState.VerifyUnknown&&(p.NextVerifyUtc==null||p.NextVerifyUtc<=now)||
                 p.State==PaymentAttemptState.Verifying&&p.LeaseUntilUtc<=now))
                .OrderBy(x=>x.UpdatedUtc).ThenBy(x=>x.Id).Select(x=>new{x.Authority,x.Mode}).Take(25).ToListAsync(ct);
        },ct);
        foreach(var authority in due)await ReconcileAsync(authority.Authority,ct,(ZarinpalMode)authority.Mode);
    }

    private static Task<bool> IsAdmin(KhatoonDbContext db,long id,CancellationToken ct)=>id<=0?Task.FromResult(false):
        db.UserRoles.AnyAsync(x=>x.UserId==id&&db.Roles.Any(r=>r.Id==x.RoleId&&r.NormalizedName=="ADMINISTRATOR"),ct);
    internal Task<IReadOnlyList<ReviewQueueEntry>> ReviewsAsync(long administratorId,CancellationToken ct=default)
        =>Transaction<IReadOnlyList<ReviewQueueEntry>>(async db=>
        {
            if(!await IsAdmin(db,administratorId,ct))return [];
            return await (from p in db.PaymentAttempts.AsNoTracking()
                join o in db.Orders.AsNoTracking() on p.OrderId equals o.Id
                where !o.IsRehearsal&&(p.Mode==2||p.Mode==3)&&p.ApplicationOutcome==PaymentApplicationOutcome.ManualReview&&!db.PaymentReviewResolutions.Any(x=>x.PaymentAttemptId==p.Id)
                orderby p.UpdatedUtc,p.Id select new ReviewQueueEntry(p.Id,o.Number,p.ReviewReason,p.UpdatedUtc)).Take(100).ToListAsync(ct);
        },ct);
    internal Task<bool> RecordReviewAsync(long administratorId,Guid attemptId,Guid eventId,PaymentReviewAction action,CancellationToken ct=default)
        =>Transaction(async db=>
        {
            if(!Enum.IsDefined(action)||attemptId==Guid.Empty||eventId==Guid.Empty||!await IsAdmin(db,administratorId,ct))return false;
            var prior=await db.PaymentReviewEvents.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==eventId,ct);
            if(prior is not null)return prior.AdministratorId==administratorId&&prior.PaymentAttemptId==attemptId&&prior.Action==action;
            if(!await db.PaymentAttempts.AnyAsync(x=>x.Id==attemptId&&(x.Mode==2||x.Mode==3)&&x.ApplicationOutcome==PaymentApplicationOutcome.ManualReview,ct)||
                await db.PaymentReviewResolutions.AnyAsync(x=>x.PaymentAttemptId==attemptId,ct))return false;
            db.PaymentReviewEvents.Add(PaymentReviewEvent.Create(eventId,attemptId,administratorId,action,Now()));return true;
        },ct);
}
