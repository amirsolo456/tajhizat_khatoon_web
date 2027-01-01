using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services.Payments;

public sealed record OrderPaymentView(string? MethodTitle,long GoodsIrr,long? DeliveryIrr,long? PayableIrr,bool Verified,
    bool CanStart,bool CanCancel,bool ReviewRequired,bool AwaitingReconciliation,bool ReversedRelease=false,bool RequestUncertain=false,bool RequestRejected=false);

internal static class OrderPayablePresentation
{
    internal static async Task<OrderPaymentView?> ReadAsync(KhatoonDbContext db,Order order,CancellationToken ct,PaymentRuntime? runtime=null)
    {
        if(order.IsRehearsal)return null;
        var snapshot=await db.OrderDeliverySnapshots.AsNoTracking().SingleOrDefaultAsync(x=>x.OrderId==order.Id,ct);
        var amount=runtime is not null&&runtime.Integrity is null?null:
            await FrozenOrderPayable.VerifiedAmountAsync(db,order,snapshot,ct,runtime?.Integrity);
        // Any malformed/mismatched attempt is a blocker, including wrong mode.
        var attempt=await db.PaymentAttempts.AsNoTracking().SingleOrDefaultAsync(p=>p.OrderId==order.Id,ct);
        var live=attempt?.Mode is 2 or 3;
        bool verified=amount is long value&&order.Status==OrderStatus.Paid&&live&&attempt!.AmountIrr==value&&
            attempt.ApplicationOutcome==PaymentApplicationOutcome.Applied&&attempt.State==PaymentAttemptState.ReceiptVerified&&attempt.MerchantVersion is not null&&
            attempt.Reference is long reference&&(runtime is null||runtime.Integrity is {} integrity&&snapshot is not null&&integrity.VerifyReceipt(attempt,snapshot.ApprovalDigest))&&order.PaymentReference==(attempt.Mode==3?"ZB-LIVE|":"ZP-LIVE|")+reference.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var active=order.Status==OrderStatus.Reserved&&order.ExpiresUtc>DateTime.UtcNow&&order.PaymentReference is null;
        var resolution=attempt is null?null:await db.PaymentReviewResolutions.AsNoTracking().SingleOrDefaultAsync(x=>x.PaymentAttemptId==attempt.Id,ct);
        bool reversed=resolution is not null&&order.Status==OrderStatus.Cancelled&&amount==resolution.PayableIrr&&live&&attempt!.ApplicationOutcome==PaymentApplicationOutcome.ManualReview;
        bool review=attempt?.ApplicationOutcome==PaymentApplicationOutcome.ManualReview&&!reversed||attempt is not null&&!live||
            order.Status==OrderStatus.Paid&&!verified||amount is null||
            attempt?.Authority is not null&&runtime is not null&&(runtime.Integrity is not {} requestGuard||snapshot is null||!requestGuard.VerifyRequest(attempt,snapshot.ApprovalDigest));
        bool start=active&&amount is not null&&!review&&(attempt is null||live&&attempt.ApplicationOutcome is null&&
            attempt.AmountIrr==amount&&attempt.State is PaymentAttemptState.Created or PaymentAttemptState.AuthorityReady);
        bool cancel=active&&!review&&(attempt is null||live&&attempt.ApplicationOutcome is null&&
            attempt.State is PaymentAttemptState.Created or PaymentAttemptState.RequestRejected);
        bool pending=attempt is not null&&!verified&&!review&&!reversed&&attempt.State is not (PaymentAttemptState.Created or PaymentAttemptState.RequestRejected);
        bool uncertain=live&&!verified&&!reversed&&attempt!.State==PaymentAttemptState.RequestUnknown;
        bool rejected=live&&!verified&&!review&&!reversed&&attempt!.State==PaymentAttemptState.RequestRejected;
        return new(snapshot?.MethodTitle,order.TotalIrr,amount is null?null:snapshot?.DeliveryFeeIrr,amount,verified,start,cancel,review,pending,reversed,uncertain,rejected);
    }
}
