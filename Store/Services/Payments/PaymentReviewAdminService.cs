using System.Data;
using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services.Payments;

public sealed record AdminPaymentReviewRow(Guid AttemptId,long OrderId,string Number,long AmountIrr,PaymentReviewReason? Reason,
    DateTime UpdatedUtc,int AuditCount);
public sealed class PaymentReviewAdminService(KhatoonDbContext db)
{
    private Task<bool> IsAdmin(long id,CancellationToken ct)=>id<=0?Task.FromResult(false):
        db.UserRoles.AnyAsync(x=>x.UserId==id&&db.Roles.Any(r=>r.Id==x.RoleId&&r.NormalizedName=="ADMINISTRATOR"),ct);
    public async Task<IReadOnlyList<AdminPaymentReviewRow>> ReadAsync(long administratorId,CancellationToken ct)
    {
        if(!await IsAdmin(administratorId,ct))return [];
        return await (from p in db.PaymentAttempts.AsNoTracking()
            join o in db.Orders.AsNoTracking() on p.OrderId equals o.Id
            where p.Mode==(byte)ZarinpalMode.Live&&!o.IsRehearsal&&p.ApplicationOutcome==PaymentApplicationOutcome.ManualReview
            orderby p.UpdatedUtc,p.Id
            select new AdminPaymentReviewRow(p.Id,o.Id,o.Number,p.AmountIrr,p.ReviewReason,p.UpdatedUtc,
                db.PaymentReviewEvents.Count(x=>x.PaymentAttemptId==p.Id))).Take(100).ToListAsync(ct);
    }
    public async Task<bool> RecordAsync(long administratorId,Guid attemptId,Guid operation,PaymentReviewAction action,CancellationToken ct)
    {
        if(!Enum.IsDefined(action)||attemptId==Guid.Empty||operation==Guid.Empty)return false;
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
        await OrderSettingsService.LockAsync(db,ct);
        if(!await IsAdmin(administratorId,ct))return false;
        var prior=await db.PaymentReviewEvents.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==operation,ct);
        if(prior is not null)return prior.AdministratorId==administratorId&&prior.PaymentAttemptId==attemptId&&prior.Action==action;
        if(!await db.PaymentAttempts.AnyAsync(x=>x.Id==attemptId&&x.Mode==(byte)ZarinpalMode.Live&&x.ApplicationOutcome==PaymentApplicationOutcome.ManualReview,ct))return false;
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
