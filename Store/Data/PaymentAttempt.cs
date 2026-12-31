using Store.Services.Payments;

namespace Store.Data;

// These values are persisted; never renumber. A provider receipt is evidence,
// not a paid Order; B2 must apply it and consume reservations atomically.
public enum PaymentAttemptState : byte
{
    Created=1, Requesting=2, RequestUnknown=3, AuthorityReady=4,
    Verifying=5, VerifyUnknown=6, ReconciliationRequired=7,
    ReceiptVerified=8, RequestRejected=9
}

public sealed class PaymentAttempt
{
    private PaymentAttempt() { }
    public Guid Id { get; private set; }
    public long OrderId { get; private set; }
    public byte Mode { get; private set; }
    public long AmountIrr { get; private set; }
    public PaymentAttemptState State { get; private set; }
    public string? Authority { get; private set; }
    public long? Reference { get; private set; }
    public DateTime CreatedUtc { get; private set; }
    public DateTime UpdatedUtc { get; private set; }
    public DateTime? EvidenceUtc { get; private set; }
    public Guid? LeaseToken { get; private set; }
    public DateTime? LeaseUntilUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    // A caller must load the owned Order in a transaction. No customer-facing
    // entry point exists yet. Only one attempt per order is allowed in B1.
    public static PaymentAttempt Create(Order order, long customerId, Guid operationId, ZarinpalMode mode, DateTime nowUtc)
    {
        if (nowUtc.Kind != DateTimeKind.Utc || customerId <= 0 || operationId == Guid.Empty ||
            order.Id <= 0 || order.CustomerId != customerId || order.Status != OrderStatus.Reserved ||
            order.ExpiresUtc <= nowUtc || !ZarinpalGateway.ValidAmount(order.TotalIrr) ||
            mode is not (ZarinpalMode.Live or ZarinpalMode.Sandbox) ||
            order.IsRehearsal != (mode == ZarinpalMode.Sandbox))
            throw new InvalidOperationException("Payment attempt cannot be created.");
        return new PaymentAttempt
        {
            Id=operationId, OrderId=order.Id, Mode=(byte)mode, AmountIrr=order.TotalIrr,
            State=PaymentAttemptState.Created, CreatedUtc=nowUtc, UpdatedUtc=nowUtc
        };
    }

    // Save and commit the rowversion-protected lease BEFORE external I/O.
    // RequestUnknown is never eligible for a repeat request.
    public Guid BeginRequest(DateTime nowUtc) => Begin(PaymentAttemptState.Created, PaymentAttemptState.Requesting, nowUtc);
    public Guid BeginVerify(DateTime nowUtc)
    {
        if (State is not (PaymentAttemptState.AuthorityReady or PaymentAttemptState.VerifyUnknown))
            throw new InvalidOperationException("Payment attempt cannot be verified.");
        return Begin(State, PaymentAttemptState.Verifying, nowUtc);
    }

    private Guid Begin(PaymentAttemptState expected, PaymentAttemptState next, DateTime nowUtc)
    {
        CheckTime(nowUtc);
        if (State != expected) throw new InvalidOperationException("Payment attempt is not available.");
        var token=Guid.NewGuid();
        LeaseToken=token;
        LeaseUntilUtc=nowUtc.AddMinutes(2);
        State=next;
        UpdatedUtc=nowUtc;
        return token;
    }

    // Stale workers are rejected, even if they later return successful results.
    // Unknown request outcomes require merchant reconciliation, not a second request.
    public bool CompleteRequest(Guid token, ZarinpalRequestResult result, DateTime nowUtc)
    {
        if (!OwnsLease(token, PaymentAttemptState.Requesting, nowUtc)) return false;
        if (result.State == ZarinpalRequestState.ReadyToRedirect && result.ProviderCode == 100 &&
            ZarinpalGateway.ValidAuthority((ZarinpalMode)Mode, result.Authority))
        {
            Authority=result.Authority;
            End(PaymentAttemptState.AuthorityReady, nowUtc);
        }
        else
            End(result.State == ZarinpalRequestState.Rejected && result.ProviderCode is < 0
                ? PaymentAttemptState.RequestRejected : PaymentAttemptState.RequestUnknown, nowUtc);
        return true;
    }

    // The authority and amount are the persisted values, never callback inputs.
    // A 101 is distinguished for reconciliation after a prior verify/crash.
    // Never call a negative verify definitive proof of non-payment.
    public bool CompleteVerify(Guid token, string authority, ZarinpalVerifyResult result, DateTime nowUtc)
    {
        if (!OwnsLease(token, PaymentAttemptState.Verifying, nowUtc) ||
            !string.Equals(Authority, authority, StringComparison.Ordinal)) return false;
        if (result.State == ZarinpalVerifyState.AlreadyVerified && result.ProviderCode == 101)
        {
            // The adapter deliberately reports no verified amount for 101.
            // Even without a reference, stop automatic verification and reconcile.
            if (result.Reference is > 0 &&
                (result.VerifiedAmountIrr is null || result.VerifiedAmountIrr == AmountIrr))
                Reference=result.Reference;
            EvidenceUtc=nowUtc;
            End(PaymentAttemptState.ReconciliationRequired, nowUtc);
        }
        else if (result.State == ZarinpalVerifyState.Verified && result.ProviderCode == 100 &&
                 result.Reference is > 0 && result.VerifiedAmountIrr == AmountIrr)
        {
            Reference=result.Reference;
            EvidenceUtc=nowUtc;
            End(PaymentAttemptState.ReceiptVerified, nowUtc);
        }
        else End(PaymentAttemptState.VerifyUnknown, nowUtc);
        return true;
    }

    public bool RecoverExpiredLease(DateTime nowUtc)
    {
        CheckTime(nowUtc);
        if (LeaseUntilUtc is not DateTime until || nowUtc < until) return false;
        if (State == PaymentAttemptState.Requesting) End(PaymentAttemptState.RequestUnknown, nowUtc);
        else if (State == PaymentAttemptState.Verifying) End(PaymentAttemptState.VerifyUnknown, nowUtc);
        else return false;
        return true;
    }

    private bool OwnsLease(Guid token, PaymentAttemptState expected, DateTime nowUtc)
    {
        CheckTime(nowUtc);
        return State == expected && token != Guid.Empty && LeaseToken == token &&
            LeaseUntilUtc is DateTime until && nowUtc < until;
    }

    private void End(PaymentAttemptState state, DateTime nowUtc)
    {
        State=state; UpdatedUtc=nowUtc; LeaseToken=null; LeaseUntilUtc=null;
    }

    private void CheckTime(DateTime nowUtc)
    {
        if (nowUtc.Kind != DateTimeKind.Utc || nowUtc < UpdatedUtc)
            throw new ArgumentException("Expected monotonic UTC time.", nameof(nowUtc));
    }
}
