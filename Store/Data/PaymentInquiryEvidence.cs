using Store.Services.Payments;

namespace Store.Data;
public enum PaymentInquiryState : byte { Pending=1, Observed=2, Unknown=3 }

// The merchant and attempt's Authority are fixed before I/O. Only authenticated
// server inquiry can fill a status; manual inputs never create evidence.
public sealed class PaymentInquiryEvidence
{
    private PaymentInquiryEvidence() { }
    public Guid Id {get;private set;}
    public Guid PaymentAttemptId {get;private set;}
    public Guid MerchantVersion {get;private set;}
    public long AdministratorId {get;private set;}
    public PaymentInquiryState State {get;private set;}
    public DateTime RequestedUtc {get;private set;}
    public DateTime DeadlineUtc {get;private set;}
    public DateTime? CompletedUtc {get;private set;}
    public ZarinpalInquiryStatus? Status {get;private set;}
    public byte[] RowVersion {get;private set;}=[];
    internal static PaymentInquiryEvidence Claim(Guid id,PaymentAttempt attempt,long admin,DateTime now)
    {
        if(id==Guid.Empty||admin<=0||attempt.Mode!=(byte)ZarinpalMode.Live||attempt.ApplicationOutcome!=PaymentApplicationOutcome.ManualReview||
           attempt.MerchantVersion is not Guid version||version==Guid.Empty||!ZarinpalGateway.ValidAuthority(ZarinpalMode.Live,attempt.Authority)||
           now.Kind!=DateTimeKind.Utc||now<attempt.CreatedUtc||now>=attempt.CreatedUtc.AddMinutes(30))
            throw new InvalidOperationException("Inquiry evidence claim requires a recent bound attempt.");
        return new(){Id=id,PaymentAttemptId=attempt.Id,MerchantVersion=version,AdministratorId=admin,State=PaymentInquiryState.Pending,
            RequestedUtc=now,DeadlineUtc=now.AddMinutes(2)};
    }
    internal bool Complete(ZarinpalInquiryResult reply,DateTime now)
    {
        if(State!=PaymentInquiryState.Pending||now.Kind!=DateTimeKind.Utc||now<RequestedUtc)return false;
        CompletedUtc=now;
        if(now<DeadlineUtc&&reply.ProviderCode==100&&reply.Status is {} status&&Enum.IsDefined(status))
        {State=PaymentInquiryState.Observed;Status=status;}
        else{State=PaymentInquiryState.Unknown;Status=null;}
        return true;
    }
}
