namespace Store.Data;

// An inventory release (not a refund or paid decision) using one matching,
// recent, server-observed terminal reversal evidence. Append-only.
public sealed class PaymentReviewResolution
{
    private PaymentReviewResolution() { }
    public Guid Id {get;private set;}
    public Guid PaymentAttemptId {get;private set;}
    public Guid InquiryId {get;private set;}
    public long AdministratorId {get;private set;}
    public long PayableIrr {get;private set;}
    public DateTime RecordedUtc {get;private set;}
    internal static PaymentReviewResolution Create(Guid id,PaymentAttempt attempt,PaymentInquiryEvidence evidence,long admin,long amount,DateTime now)
    {
        if(id==Guid.Empty||admin<=0||attempt.Id!=evidence.PaymentAttemptId||attempt.MerchantVersion!=evidence.MerchantVersion||
           attempt.ApplicationOutcome!=PaymentApplicationOutcome.ManualReview||evidence.State!=PaymentInquiryState.Observed||
           evidence.Status!=Store.Services.Payments.ZarinpalInquiryStatus.Reversed||
           evidence.CompletedUtc is not DateTime observed||now<observed||now>=observed.AddMinutes(5)||
           now>=attempt.CreatedUtc.AddMinutes(30)||amount!=attempt.AmountIrr||amount<=0||now.Kind!=DateTimeKind.Utc)
            throw new InvalidOperationException("Resolution requires fresh matching reversed inquiry evidence.");
        return new(){Id=id,PaymentAttemptId=attempt.Id,InquiryId=evidence.Id,AdministratorId=admin,PayableIrr=amount,RecordedUtc=now};
    }
}
