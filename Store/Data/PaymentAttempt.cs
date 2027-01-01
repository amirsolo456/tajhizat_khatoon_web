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

public enum PaymentApplicationOutcome : byte { Applied=1, ManualReview=2 }
public enum PaymentReviewReason : byte
{
    RequestUncertain=1, MerchantBinding=2, DuplicateAuthority=3, DuplicateReference=4,
    AlreadyVerified=5, LateOrInactiveOrder=6, AmountMismatch=7, InvalidReservation=8,
    InvalidProviderEvidence=9, StaleProviderEvidence=10, RetryExhausted=11, ReservationExpired=12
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
    public string? RequestIntegrityMac { get; private set; }
    public string? ReceiptIntegrityMac { get; private set; }
    public Guid? LeaseToken { get; private set; }
    public DateTime? LeaseUntilUtc { get; private set; }
    // This is a version identity assigned to the transport configuration, never a merchant secret.
    public Guid? MerchantVersion { get; private set; }
    public PaymentApplicationOutcome? ApplicationOutcome { get; private set; }
    public PaymentReviewReason? ReviewReason { get; private set; }
    public DateTime? ApplicationUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];
    public int VerificationClaims { get; private set; }
    public DateTime? NextVerifyUtc { get; private set; }
    internal const int MaximumLiveVerificationClaims=3;

    // A caller must load the owned Order in a transaction. No customer-facing
    // entry point exists yet. Only one attempt per order is allowed in B1.
    public static PaymentAttempt Create(Order order, long customerId, Guid operationId, ZarinpalMode mode, DateTime nowUtc)
    {
        if (nowUtc.Kind != DateTimeKind.Utc || customerId <= 0 || operationId == Guid.Empty ||
            order.Id <= 0 || order.CustomerId != customerId || order.Status != OrderStatus.Reserved ||
            order.ExpiresUtc <= nowUtc || !ZarinpalGateway.ValidAmount(order.TotalIrr) ||
            mode != ZarinpalMode.Sandbox || !order.IsRehearsal)
            throw new InvalidOperationException("Payment attempt cannot be created.");
        return new PaymentAttempt
        {
            Id=operationId, OrderId=order.Id, Mode=(byte)mode, AmountIrr=order.TotalIrr,
            State=PaymentAttemptState.Created, CreatedUtc=nowUtc, UpdatedUtc=nowUtc
        };
    }

    internal static PaymentAttempt CreateBoundRehearsal(Order order,long customerId,Guid operationId,
        Guid merchantVersion,DateTime nowUtc)
    {
        if(merchantVersion==Guid.Empty)throw new ArgumentException("Version required.",nameof(merchantVersion));
        var attempt=Create(order,customerId,operationId,ZarinpalMode.Sandbox,nowUtc);
        attempt.MerchantVersion=merchantVersion;
        return attempt;
    }

    // Never use the rehearsal factory for a live-shaped order. This factory is
    // currently reachable only from offline tests; no live coordinator/route.
    internal static PaymentAttempt CreateBoundLive(Order order,OrderDeliverySnapshot? snapshot,long customerId,Guid operationId,
        Guid merchantVersion,DateTime nowUtc,ZarinpalMode mode=ZarinpalMode.Live)
    {
        if(mode is not (ZarinpalMode.Live or ZarinpalMode.ZibalLive)||order.IsRehearsal||customerId<=0||order.CustomerId!=customerId||order.Id<=0||operationId==Guid.Empty||
           merchantVersion==Guid.Empty||nowUtc.Kind!=DateTimeKind.Utc||order.Status!=OrderStatus.Reserved||
           order.ExpiresUtc<=nowUtc||order.PaymentReference is not null||
           Store.Services.FrozenOrderPayable.Resolve(order,snapshot) is not long amount)
            throw new InvalidOperationException("Live payment requires a frozen approved payable amount and merchant binding.");
        if(mode==ZarinpalMode.ZibalLive&&!ZibalGateway.ValidAmount(amount))throw new InvalidOperationException("Invalid Zibal amount.");
        return new PaymentAttempt {Id=operationId,OrderId=order.Id,Mode=(byte)mode,AmountIrr=amount,
            State=PaymentAttemptState.Created,CreatedUtc=nowUtc,UpdatedUtc=nowUtc,MerchantVersion=merchantVersion};
    }

    internal void SealRequest(PaymentIntegrity integrity,string orderMac,ZarinpalRequestResult reply)
    {
        if(RequestIntegrityMac is not null)throw new InvalidOperationException("Authority seal already exists.");
        RequestIntegrityMac=integrity.SignRequest(this,orderMac,reply);
    }

    internal void SealVerifiedReceipt(PaymentIntegrity integrity,string orderMac,ZarinpalVerifyResult reply)
    {
        if(ReceiptIntegrityMac is not null)throw new InvalidOperationException("Receipt seal already exists.");
        ReceiptIntegrityMac=integrity.SignReceipt(this,orderMac,reply);
    }

    internal void RecordApplication(DateTime nowUtc)
    {
        CheckTime(nowUtc);
        if(ApplicationOutcome is not null || MerchantVersion is null ||
           State!=PaymentAttemptState.ReceiptVerified || Reference is not >0)
            throw new InvalidOperationException("Receipt cannot be applied.");
        ApplicationOutcome=PaymentApplicationOutcome.Applied; ApplicationUtc=nowUtc;
    }

    internal void RecordReview(PaymentReviewReason reason,DateTime nowUtc)
    {
        CheckTime(nowUtc);
        if(ApplicationOutcome is not null || !Enum.IsDefined(reason) ||
           State is PaymentAttemptState.Requesting or PaymentAttemptState.Verifying)
            throw new InvalidOperationException("Attempt cannot be quarantined.");
        ApplicationOutcome=PaymentApplicationOutcome.ManualReview; ReviewReason=reason; ApplicationUtc=nowUtc;
    }

    // Save and commit the rowversion-protected lease BEFORE external I/O.
    // RequestUnknown is never eligible for a repeat request.
    public Guid BeginRequest(DateTime nowUtc)
        => Mode==(byte)ZarinpalMode.Sandbox?Begin(PaymentAttemptState.Created,PaymentAttemptState.Requesting,nowUtc):
            throw new InvalidOperationException("Use guarded live request path.");
    internal Guid BeginLiveRequest(DateTime nowUtc)
        => (Mode is 2 or 3)&&MerchantVersion is not null?Begin(PaymentAttemptState.Created,PaymentAttemptState.Requesting,nowUtc):
            throw new InvalidOperationException("Live merchant binding required.");
    internal Guid BeginLiveVerify(DateTime nowUtc)
    {
        if(Mode is not (2 or 3)||MerchantVersion is null||VerificationClaims>=MaximumLiveVerificationClaims||
           NextVerifyUtc is DateTime next&&nowUtc<next||
           State is not (PaymentAttemptState.AuthorityReady or PaymentAttemptState.VerifyUnknown))
            throw new InvalidOperationException("Live verification unavailable.");
        var token=Begin(State,PaymentAttemptState.Verifying,nowUtc);
        VerificationClaims++;
        NextVerifyUtc=nowUtc.AddSeconds(30);
        return token;
    }
    public Guid BeginVerify(DateTime nowUtc)
    {
        if (Mode!=(byte)ZarinpalMode.Sandbox||State is not (PaymentAttemptState.AuthorityReady or PaymentAttemptState.VerifyUnknown))
            throw new InvalidOperationException("Payment attempt cannot be verified.");
        return Begin(State, PaymentAttemptState.Verifying, nowUtc);
    }

    private Guid Begin(PaymentAttemptState expected, PaymentAttemptState next, DateTime nowUtc)
    {
        CheckTime(nowUtc);
        if (ApplicationOutcome is not null || State != expected) throw new InvalidOperationException("Payment attempt is not available.");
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
        if (result.State == ZarinpalVerifyState.AlreadyVerified && result.ProviderCode == (Mode==3?201:101))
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
        if (ApplicationOutcome is not null || LeaseUntilUtc is not DateTime until || nowUtc < until) return false;
        if (State == PaymentAttemptState.Requesting) End(PaymentAttemptState.RequestUnknown, nowUtc);
        else if (State == PaymentAttemptState.Verifying) End(PaymentAttemptState.VerifyUnknown, nowUtc);
        else return false;
        return true;
    }

    private bool OwnsLease(Guid token, PaymentAttemptState expected, DateTime nowUtc)
    {
        CheckTime(nowUtc);
        return ApplicationOutcome is null && State == expected && token != Guid.Empty && LeaseToken == token &&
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
