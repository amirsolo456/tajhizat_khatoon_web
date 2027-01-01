namespace Store.Data;

// These values are persisted. Fulfillment is separate from financial status.
public enum OrderFulfillmentState : byte { Packing=1, Dispatched=2, Delivered=3, ReadyForPickup=4, Collected=5 }

public sealed class OrderFulfillmentEvent
{
    private OrderFulfillmentEvent() { }
    public Guid Id {get;private set;}
    public long OrderId {get;private set;}
    public long AdministratorId {get;private set;}
    public byte Sequence {get;private set;}
    public DeliveryMethodKind Kind {get;private set;}
    public OrderFulfillmentState State {get;private set;}
    public Guid? PreviousId {get;private set;}
    public string? Carrier {get;private set;}
    public string? Tracking {get;private set;}
    public DateTime RecordedUtc {get;private set;}

    internal static OrderFulfillmentEvent Create(Guid id,long orderId,long administratorId,byte sequence,DeliveryMethodKind kind,
        OrderFulfillmentState state,Guid? previousId,string? carrier,string? tracking,DateTime now)
        =>new(){Id=id,OrderId=orderId,AdministratorId=administratorId,Sequence=sequence,Kind=kind,State=state,
            PreviousId=previousId,Carrier=carrier,Tracking=tracking,RecordedUtc=now};
}
