namespace Store.Data;

public enum OrderHistoryActor : byte { Customer=1, Administrator=2, System=3, RehearsalVerification=4, LegacySnapshot=5, VerifiedGateway=6 }

// Append-only. A legacy snapshot records the state observed at upgrade, not
// a reconstructed event or an invented historical actor.
public sealed class OrderHistory
{
    public long Id {get;set;}
    public long OrderId {get;set;}
    public Order Order {get;set;}=null!;
    public OrderStatus? FromStatus {get;set;}
    public OrderStatus ToStatus {get;set;}
    public OrderHistoryActor Actor {get;set;}
    public string? ActorId {get;set;}
    public string? ActorLabel {get;set;}
    public string? Reason {get;set;}
    public DateTime RecordedUtc {get;set;}
}
