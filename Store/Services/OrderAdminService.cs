using Microsoft.EntityFrameworkCore;
using Store.Data;
using Store.Services.Payments;

namespace Store.Services;

public sealed record AdminOrderRow(long Id,string Number,string RecipientName,string RecipientPhone,OrderStatus Status,bool IsRehearsal,
    long TotalIrr,long Quantity,DateTime CreatedUtc,DateTime ExpiresUtc,bool IntegrityReview=false);
public sealed record AdminOrderPage(IReadOnlyList<AdminOrderRow> Rows,int Page,int Pages,int Total);
public sealed record AdminOrderAllocation(string Sku,string Warehouse,string WarehouseCode,int Quantity,OrderReservationStatus Status,
    DateTime CreatedUtc,DateTime? CompletedUtc);
public sealed record AdminOrderDetail(Order Order,IReadOnlyList<AdminOrderAllocation> Allocations,IReadOnlyList<OrderHistory> History,bool CanCancel,OrderPaymentView? Payment=null,AdminFulfillmentView? Fulfillment=null);
public static class OrderPresentation
{
    public static string StatusLabel(OrderStatus status,bool rehearsal,bool elapsed=false)=>status switch
    {
        OrderStatus.Reserved=>elapsed?"در انتظار آزادسازی":"رزرو موقت",
        OrderStatus.Cancelled=>"لغو شده",
        OrderStatus.Expired=>"منقضی شده",
        OrderStatus.Paid=>rehearsal?"آزمون کسر موجودی (بدون پرداخت واقعی)":"وضعیت پرداخت‌شده ثبت شده",
        _=>"نامشخص"
    };
    public static string StatusClass(OrderStatus status)=>status switch {OrderStatus.Reserved=>"draft",OrderStatus.Paid=>"published",OrderStatus.Cancelled=>"archived",_=>"inactive"};
    public static string AllocationLabel(OrderReservationStatus status)=>status switch
    {
        OrderReservationStatus.Held=>"رزروشده",OrderReservationStatus.Released=>"آزادشده",OrderReservationStatus.Consumed=>"کسرشده",_=>"نامشخص"
    };
    public static string ActorLabel(OrderHistory history)=>history.Actor switch
    {
        OrderHistoryActor.Administrator=>"مدیر: "+(history.ActorLabel??history.ActorId??"—"),
        OrderHistoryActor.Customer=>"مشتری",
        OrderHistoryActor.System=>"سامانه",
        OrderHistoryActor.VerifiedGateway=>"تأیید سروری درگاه",
        OrderHistoryActor.RehearsalVerification=>"آزمون داخلی (بدون پرداخت واقعی)",
        OrderHistoryActor.LegacySnapshot=>"ثبت وضعیت موجود هنگام ارتقا",
        _=>"نامشخص"
    };
}

/// <summary>Administrator-only read projection and explicit cancellation, with no arbitrary status writes.</summary>
public sealed class OrderAdminService(KhatoonDbContext db,OrderLifecycleService lifecycle,OrderRehearsalPolicy policy,OrderSettingsService settings,PaymentRuntime? runtime=null)
{
    public const int PageSize=20;
    public static string NormalizeStatus(string? value)=>value is "reserved" or "cancelled" or "expired" or "paid"?value:"";
    public static string NormalizeKind(string? value)=>value is "rehearsal" or "live"?value:"";
    public static string NormalizeQuery(string? value)=>CatalogRules.SearchText(value is {Length:>100}?value[..100]:value);

    public async Task<AdminOrderPage> ListAsync(string? search,string? status,string? kind,int page,CancellationToken ct)
    {
        var query=db.Orders.AsNoTracking();
        var term=NormalizeQuery(search);
        if(term.Length>0)
        {
            var upper=term.ToUpperInvariant();
            var normalizedPhone=CustomerPhone.Normalize(term)??term;
            // Accept partial domestic mobiles as well as a normalized international number.
            if(term.StartsWith("09",StringComparison.Ordinal)&&term.All(char.IsAsciiDigit))normalizedPhone="+98"+term[1..];
            query=query.Where(o=>o.Number.Contains(upper)||o.RecipientName.Replace("ي","ی").Replace("ك","ک").Contains(term)
                ||o.RecipientPhone.Contains(term)||o.RecipientPhone.Contains(normalizedPhone)
                ||o.Customer.Phone.Contains(term)||o.Customer.Phone.Contains(normalizedPhone)
                ||(o.Customer.Name!=null&&o.Customer.Name.Replace("ي","ی").Replace("ك","ک").Contains(term))
                ||o.Items.Any(i=>i.Sku.Contains(upper)||i.ProductName.Replace("ي","ی").Replace("ك","ک").Contains(term)));
        }
        var filter=NormalizeStatus(status) switch
        {
            "reserved"=>(OrderStatus?)OrderStatus.Reserved,"cancelled"=>OrderStatus.Cancelled,"expired"=>OrderStatus.Expired,"paid"=>OrderStatus.Paid,_=>null
        };
        if(filter is {} selected)query=query.Where(o=>o.Status==selected);
        if(NormalizeKind(kind)=="rehearsal")query=query.Where(o=>o.IsRehearsal);
        else if(NormalizeKind(kind)=="live")query=query.Where(o=>!o.IsRehearsal);
        var total=await query.CountAsync(ct);var pages=Math.Max(1,(int)Math.Ceiling(total/(double)PageSize));
        page=Math.Clamp(page,1,pages);
        var rows=await query.OrderByDescending(o=>o.Id).Skip((page-1)*PageSize).Take(PageSize)
            .Select(o=>new AdminOrderRow(o.Id,o.Number,o.RecipientName,o.RecipientPhone,o.Status,o.IsRehearsal,o.TotalIrr,
                o.Items.Sum(i=>(long)i.Quantity),o.CreatedUtc,o.ExpiresUtc)).ToListAsync(ct);
        if(runtime is not null)
            for(var i=0;i<rows.Count;i++)
            {
                var row=rows[i];
                if(row.IsRehearsal||row.Status!=OrderStatus.Paid)continue;
                var detail=await db.Orders.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==row.Id,ct);
                if(detail is null||(await OrderPayablePresentation.ReadAsync(db,detail,ct,runtime))?.Verified!=true)
                    rows[i]=row with {IntegrityReview=true};
            }
        return new(rows,page,pages,total);
    }
    public async Task<AdminOrderDetail?> ReadAsync(long id,CancellationToken ct)
    {
        if(id<=0)return null;
        // A transaction using the existing order lock gives the real snapshot, allocation and
        // history from one consistent point, including concurrent expiry/cancel.
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted,ct);
        await settings.LockAsync(ct);
        var order=await db.Orders.AsNoTracking().Include(o=>o.Customer).Include(o=>o.Items).SingleOrDefaultAsync(o=>o.Id==id,ct);
        if(order is null)return null;
        var allocations=await (from r in db.OrderReservations.AsNoTracking()
            join i in db.OrderItems.AsNoTracking() on new {r.OrderId,r.ProductVariantId} equals new {i.OrderId,i.ProductVariantId}
            join w in db.Warehouses.AsNoTracking() on r.WarehouseId equals w.Id
            where r.OrderId==id
            orderby r.ProductVariantId,r.WarehouseId
            select new AdminOrderAllocation(i.Sku,w.Name,w.Code,r.Quantity,r.Status,r.CreatedUtc,r.CompletedUtc)).ToListAsync(ct);
        var history=await db.OrderStatusHistory.AsNoTracking().Where(h=>h.OrderId==id).OrderBy(h=>h.Id).ToListAsync(ct);
        var payment=await OrderPayablePresentation.ReadAsync(db,order,ct,runtime);
        var fulfillment=await OrderFulfillmentService.ReadAsync(db,order,ct,runtime);
        await tx.CommitAsync(ct);
        return new(order,allocations,history,policy.IsRehearsalDatabase&&order.IsRehearsal&&order.Status==OrderStatus.Reserved&&order.ExpiresUtc>DateTime.UtcNow,payment,fulfillment);
    }
    public async Task<OrderResult> CancelAsync(long id,string? revision,string? reason,string adminId,string adminLabel,CancellationToken ct)
    {
        var number=await db.Orders.AsNoTracking().Where(o=>o.Id==id).Select(o=>o.Number).SingleOrDefaultAsync(ct);
        return number is null?new(OrderOutcome.NotFound,"سفارش پیدا نشد.")
            :await lifecycle.CancelByAdminAsync(number,revision,reason,adminId,adminLabel,ct);
    }
}
