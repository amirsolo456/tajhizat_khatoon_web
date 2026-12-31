namespace Store.Data;

public enum PaymentReviewAction : byte { Acknowledged=1, ProviderInvestigationRequested=2, Escalated=3 }

// Immutable administrative audit. No arbitrary notes, PAN, secret, proof of
// payment, or manual mark-paid/refund/release operations. Separate remediation
// requires verified provider evidence and an explicit later workflow.
public sealed class PaymentReviewEvent
{
    private PaymentReviewEvent() { }
    public Guid Id { get; private set; }
    public Guid PaymentAttemptId { get; private set; }
    public long AdministratorId { get; private set; }
    public PaymentReviewAction Action { get; private set; }
    public DateTime RecordedUtc { get; private set; }

    internal static PaymentReviewEvent Create(Guid id,Guid attempt,long administrator,PaymentReviewAction action,DateTime utc)
    {
        if(id==Guid.Empty||attempt==Guid.Empty||administrator<=0||!Enum.IsDefined(action)||utc.Kind!=DateTimeKind.Utc)
            throw new InvalidOperationException("Invalid review audit.");
        return new(){Id=id,PaymentAttemptId=attempt,AdministratorId=administrator,Action=action,RecordedUtc=utc};
    }
}
