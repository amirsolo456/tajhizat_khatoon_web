using System.Data;
using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services.Payments;

public sealed record AdminPaymentReviewRow(Guid AttemptId,long OrderId,string Number,long AmountIrr,PaymentReviewReason? Reason,
    DateTime UpdatedUtc,int AuditCount,bool CanInquire=false,Guid? InquiryId=null,PaymentInquiryState? InquiryState=null,ZarinpalInquiryStatus? InquiryStatus=null,DateTime? ObservedUtc=null,bool CanRelease=false);
public sealed record AdminPaymentResolutionRow(long OrderId,string Number,long PayableIrr,DateTime RecordedUtc);
public sealed class PaymentReviewAdminService(KhatoonDbContext db)
{
    private Task<bool> IsAdmin(long id,CancellationToken ct)=>id<=0?Task.FromResult(false):
        db.UserRoles.AnyAsync(x=>x.UserId==id&&db.Roles.Any(r=>r.Id==x.RoleId&&r.NormalizedName=="ADMINISTRATOR"),ct);
    public async Task<IReadOnlyList<AdminPaymentReviewRow>> ReadAsync(long administratorId,CancellationToken ct)
    {
        if(!await IsAdmin(administratorId,ct))return [];
        var candidates=await (from p in db.PaymentAttempts.AsNoTracking()
            join o in db.Orders.AsNoTracking() on p.OrderId equals o.Id
            where p.Mode==(byte)ZarinpalMode.Live&&!o.IsRehearsal&&p.ApplicationOutcome==PaymentApplicationOutcome.ManualReview&&!db.PaymentReviewResolutions.Any(x=>x.PaymentAttemptId==p.Id)
            orderby p.UpdatedUtc,p.Id
            select new {p.Id,p.AmountIrr,p.ReviewReason,p.UpdatedUtc,p.CreatedUtc,p.Authority,p.MerchantVersion,OrderId=o.Id,o.Number,o.Status,
                AuditCount=db.PaymentReviewEvents.Count(x=>x.PaymentAttemptId==p.Id)}).Take(100).ToListAsync(ct);
        var ids=candidates.Select(x=>x.Id).ToArray();
        // One latest observation per attempt, no raw Authority leaves this service.
        var evidence=await db.PaymentInquiryEvidence.AsNoTracking().Where(x=>ids.Contains(x.PaymentAttemptId))
            .OrderByDescending(x=>x.RequestedUtc).ThenByDescending(x=>x.Id).ToListAsync(ct);
        var now=DateTime.UtcNow;
        return candidates.Select(x=>
        {
            var last=evidence.FirstOrDefault(e=>e.PaymentAttemptId==x.Id);
            bool eligible=x.MerchantVersion is not null&&ZarinpalGateway.ValidAuthority(ZarinpalMode.Live,x.Authority)&&now<x.CreatedUtc.AddMinutes(30);
            bool release=eligible&&x.Status==OrderStatus.Reserved&&last?.State==PaymentInquiryState.Observed&&
                last.Status==ZarinpalInquiryStatus.Reversed&&last.MerchantVersion==x.MerchantVersion&&last.CompletedUtc is DateTime completed&&now>=completed&&now<completed.AddMinutes(5);
            return new AdminPaymentReviewRow(x.Id,x.OrderId,x.Number,x.AmountIrr,x.ReviewReason,x.UpdatedUtc,x.AuditCount,eligible,last?.Id,last?.State,last?.Status,last?.CompletedUtc,release);
        }).ToArray();
    }
    public async Task<IReadOnlyList<AdminPaymentResolutionRow>> ResolutionsAsync(long administratorId,CancellationToken ct)
    {
        if(!await IsAdmin(administratorId,ct))return [];
        return await (from r in db.PaymentReviewResolutions.AsNoTracking()
            join p in db.PaymentAttempts.AsNoTracking() on r.PaymentAttemptId equals p.Id
            join o in db.Orders.AsNoTracking() on p.OrderId equals o.Id
            orderby r.RecordedUtc descending
            select new AdminPaymentResolutionRow(o.Id,o.Number,r.PayableIrr,r.RecordedUtc)).Take(100).ToListAsync(ct);
    }
    public async Task<bool> RecordAsync(long administratorId,Guid attemptId,Guid operation,PaymentReviewAction action,CancellationToken ct)
    {
        if(!Enum.IsDefined(action)||attemptId==Guid.Empty||operation==Guid.Empty)return false;
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await OrderSettingsService.LockAsync(db,ct);
        if(!await IsAdmin(administratorId,ct))return false;
        var prior=await db.PaymentReviewEvents.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==operation,ct);
        if(prior is not null)return prior.AdministratorId==administratorId&&prior.PaymentAttemptId==attemptId&&prior.Action==action;
        if(!await db.PaymentAttempts.AnyAsync(x=>x.Id==attemptId&&x.Mode==(byte)ZarinpalMode.Live&&x.ApplicationOutcome==PaymentApplicationOutcome.ManualReview,ct)||
            await db.PaymentReviewResolutions.AnyAsync(x=>x.PaymentAttemptId==attemptId,ct))return false;
        db.PaymentReviewEvents.Add(PaymentReviewEvent.Create(operation,attemptId,administratorId,action,DateTime.UtcNow));
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return true;
    }
    public static string Reason(PaymentReviewReason? reason)=>reason switch
    {
        PaymentReviewReason.RequestUncertain=>"پاسخ درخواست نامشخص",
        PaymentReviewReason.MerchantBinding=>"نسخه پذیرنده در دسترس نیست",
        PaymentReviewReason.DuplicateAuthority=>"شناسه درگاه تکراری",
        PaymentReviewReason.DuplicateReference=>"شماره مرجع تکراری",
        PaymentReviewReason.AlreadyVerified=>"تأیید قبلی بدون رسید پایدار",
        PaymentReviewReason.LateOrInactiveOrder=>"دیررس یا سفارش غیرفعال",
        PaymentReviewReason.AmountMismatch=>"مغایرت مبلغ",
        PaymentReviewReason.InvalidReservation=>"مغایرت رزرو موجودی",
        PaymentReviewReason.InvalidProviderEvidence=>"شواهد ناقص درگاه",
        PaymentReviewReason.StaleProviderEvidence=>"پاسخ خارج از مهلت",
        PaymentReviewReason.RetryExhausted=>"پایان تلاش‌های بررسی",
        PaymentReviewReason.ReservationExpired=>"مهلت رزرو با پرداخت نامشخص",
        _=>"نیازمند بررسی"
    };
}
