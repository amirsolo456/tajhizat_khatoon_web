using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Store.Data;
using Store.Services.Payments;

namespace Store.Services;

public sealed record CustomerOrderRow(string Number,OrderStatus Status,bool IsRehearsal,long TotalIrr,long Quantity,int ItemCount,
    string? FirstProductName,DateTime CreatedUtc,DateTime ExpiresUtc,bool IntegrityReview=false);
public sealed record CustomerOrderPage(IReadOnlyList<CustomerOrderRow> Rows,int Page,int Pages,int Total);
public sealed record CustomerOrderEvent(OrderStatus? FromStatus,OrderStatus ToStatus,OrderHistoryActor Actor,DateTime RecordedUtc);
public sealed record CustomerOrderDetail(Order Order,IReadOnlyList<CustomerOrderEvent> History,bool CanCancel,OrderPaymentView? Payment=null,OrderFulfillmentView? Fulfillment=null);

public static class CustomerOrderPresentation
{
    // Iran civil time; stored dates remain UTC. Format the read-only UI consistently.
    public static string LocalDate(DateTime utc)
    {
        var local=new DateTimeOffset(DateTime.SpecifyKind(utc,DateTimeKind.Utc)).ToOffset(TimeSpan.FromMinutes(210)).DateTime;
        var calendar=new PersianCalendar();
        return CatalogRules.PersianDigits(FormattableString.Invariant($"{calendar.GetYear(local):0000}/{calendar.GetMonth(local):00}/{calendar.GetDayOfMonth(local):00} {local.Hour:00}:{local.Minute:00}"));
    }
    public static string UtcIso(DateTime utc)=>DateTime.SpecifyKind(utc,DateTimeKind.Utc).ToString("O",CultureInfo.InvariantCulture);
    public static string Remaining(DateTime expires,DateTime now)
    {
        var seconds=(long)Math.Max(0,Math.Ceiling((expires-now).TotalSeconds));
        return CatalogRules.PersianDigits(FormattableString.Invariant($"{seconds/3600:00}:{seconds%3600/60:00}:{seconds%60:00}"));
    }
    // Never expose internal admin names/identifiers, private reasons, payment
    // references or a reconstructed legacy event to the customer.
    public static string EventLabel(CustomerOrderEvent h)=>h.Actor switch
    {
        OrderHistoryActor.Administrator=>"لغو توسط مدیریت",
        OrderHistoryActor.Customer=>h.FromStatus is null?"ثبت سفارش":"لغو به درخواست شما",
        OrderHistoryActor.System=>"پایان مهلت رزرو؛ آزادسازی موجودی",
        OrderHistoryActor.VerifiedGateway=>"تأیید پرداخت از درگاه و ثبت کسر موجودی",
        OrderHistoryActor.RehearsalVerification=>"آزمون داخلی موجودی (بدون پرداخت واقعی)",
        OrderHistoryActor.LegacySnapshot=>"وضعیت موجود هنگام ارتقای سامانه",
        _=>"تغییر وضعیت سفارش"
    };
}

/// <summary>Owner-scoped customer reads. Rehearsal data never appears on the original/live site.</summary>
public sealed class CustomerOrderService(KhatoonDbContext db,OrderRehearsalPolicy policy,OrderSettingsService settings,PaymentRuntime? runtime=null)
{
    public const int PageSize=10;
    public static string NormalizeStatus(string? value)=>value is "reserved" or "cancelled" or "expired" or "paid"?value:"";
    public bool RehearsalAvailable=>policy.IsRehearsalDatabase;
    private IQueryable<Order> Owned(long customerId)
    {
        var allowRehearsal=policy.IsRehearsalDatabase;
        return db.Orders.AsNoTracking().Where(o=>o.CustomerId==customerId&&o.Customer.IsActive&&(!o.IsRehearsal||allowRehearsal));
    }
    public async Task<CustomerOrderPage?> ListAsync(long customerId,string? status,int page,CancellationToken ct)
    {
        if(customerId<=0||!await db.Customers.AsNoTracking().AnyAsync(c=>c.Id==customerId&&c.IsActive,ct))return null;
        var query=Owned(customerId);
        var filter=NormalizeStatus(status) switch
        {
            "reserved"=>(OrderStatus?)OrderStatus.Reserved,"cancelled"=>OrderStatus.Cancelled,"expired"=>OrderStatus.Expired,"paid"=>OrderStatus.Paid,_=>null
        };
        if(filter is {} selected)query=query.Where(o=>o.Status==selected);
        var total=await query.CountAsync(ct);var pages=Math.Max(1,(int)Math.Ceiling(total/(double)PageSize));
        page=Math.Clamp(page,1,pages);
        var rows=await query.OrderByDescending(o=>o.Id).Skip((page-1)*PageSize).Take(PageSize)
            .Select(o=>new CustomerOrderRow(o.Number,o.Status,o.IsRehearsal,o.TotalIrr,
                o.Items.Sum(i=>(long)i.Quantity),o.Items.Count,o.Items.OrderBy(i=>i.ProductVariantId).Select(i=>i.ProductName).FirstOrDefault(),o.CreatedUtc,o.ExpiresUtc)).ToListAsync(ct);
        if(runtime is not null)
            for(var i=0;i<rows.Count;i++)
            {
                var row=rows[i];
                if(row.IsRehearsal||row.Status!=OrderStatus.Paid)continue;
                var detail=await db.Orders.AsNoTracking().SingleOrDefaultAsync(x=>x.Number==row.Number&&x.CustomerId==customerId,ct);
                if(detail is null||(await OrderPayablePresentation.ReadAsync(db,detail,ct,runtime))?.Verified!=true)
                    rows[i]=row with {IntegrityReview=true};
            }
        return new(rows,page,pages,total);
    }
    public async Task<CustomerOrderDetail?> ReadAsync(long customerId,string? number,CancellationToken ct)
    {
        if(customerId<=0||string.IsNullOrEmpty(number)||number.Length>40)return null;
        await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted,ct);
        // Same short order transaction lock as admin reads/writes. Ensures the
        // displayed state and timeline are mutually consistent.
        await settings.LockAsync(ct);
        var order=await Owned(customerId).Where(o=>o.Number==number).Include(o=>o.Items).SingleOrDefaultAsync(ct);
        if(order is null)return null;
        var history=await db.OrderStatusHistory.AsNoTracking().Where(h=>h.OrderId==order.Id).OrderBy(h=>h.Id)
            .Select(h=>new CustomerOrderEvent(h.FromStatus,h.ToStatus,h.Actor,h.RecordedUtc)).ToListAsync(ct);
        var payment=await OrderPayablePresentation.ReadAsync(db,order,ct,runtime);
        var fulfillment=(await OrderFulfillmentService.ReadAsync(db,order,ct,runtime))?.CustomerView;
        await tx.CommitAsync(ct);
        return new(order,history,policy.IsRehearsalDatabase&&order.IsRehearsal&&order.Status==OrderStatus.Reserved&&order.ExpiresUtc>DateTime.UtcNow,payment,fulfillment);
    }
}
