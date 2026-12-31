using System.Globalization;
using Store.Data;

namespace Store.Services;

internal sealed record OrderHistoryIdentity(OrderHistoryActor Actor,string? Id,string? Label,string? Reason)
{
    internal static OrderHistoryIdentity Customer(long id,string reason)=>new(OrderHistoryActor.Customer,id.ToString(CultureInfo.InvariantCulture),null,reason);
    internal static OrderHistoryIdentity System(string reason)=>new(OrderHistoryActor.System,null,null,reason);
    internal static OrderHistoryIdentity VerifiedGateway()=>new(OrderHistoryActor.VerifiedGateway,null,null,"درگاه بانکی تأیید شد؛ مبلغ ثابت و موجودی تطبیق داده شد.");
    internal static OrderHistoryIdentity VerifiedRehearsal()=>new(OrderHistoryActor.RehearsalVerification,null,null,"آزمون داخلی کسر موجودی؛ بدون پرداخت واقعی");
}

internal static class OrderHistoryWriter
{
    internal static void Record(KhatoonDbContext db,Order order,OrderStatus? previous,OrderHistoryIdentity actor,DateTime now)
    {
        if(order.Id<=0||db.Database.CurrentTransaction is null)throw new InvalidOperationException("Order history requires the order transaction.");
        db.OrderStatusHistory.Add(new OrderHistory{OrderId=order.Id,FromStatus=previous,ToStatus=order.Status,Actor=actor.Actor,
            ActorId=actor.Id,ActorLabel=actor.Label,Reason=actor.Reason,RecordedUtc=now});
    }
}
