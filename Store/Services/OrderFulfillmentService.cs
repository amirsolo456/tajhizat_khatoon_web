using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;
using Store.Services.Payments;

namespace Store.Services;

public sealed record FulfillmentStep(OrderFulfillmentState State,DateTime RecordedUtc,string? Carrier,string? Tracking);
public sealed record OrderFulfillmentView(DeliveryMethodKind Kind,IReadOnlyList<FulfillmentStep> Steps);
public sealed record AdminFulfillmentAudit(Guid OperationId,long AdministratorId,OrderFulfillmentState State,DateTime RecordedUtc,string? Carrier,string? Tracking);
public sealed record AdminFulfillmentView(OrderFulfillmentView CustomerView,IReadOnlyList<AdminFulfillmentAudit> Audit,OrderFulfillmentState? Next,Guid? Revision);

public static class FulfillmentPresentation
{
    // Exact, known carrier aliases only. Keep the recorded code off outbound URLs.
    public static string? OfficialTrackingUrl(string? carrier)=>carrier?.Trim().ToLowerInvariant() switch
    {
        "پست" or "شرکت ملی پست" or "پست جمهوری اسلامی ایران" => "https://tracking.post.ir/",
        "تیپاکس" or "tipax" => "https://tipaxco.com/tracking",
        _ => null
    };
    public static string Label(OrderFulfillmentState state)=>state switch
    {
        OrderFulfillmentState.Packing=>"در حال آماده‌سازی",
        OrderFulfillmentState.Dispatched=>"تحویل به شرکت حمل",
        OrderFulfillmentState.Delivered=>"تحویل شده",
        OrderFulfillmentState.ReadyForPickup=>"آماده تحویل حضوری",
        OrderFulfillmentState.Collected=>"تحویل حضوری انجام شد",
        _=>"نامشخص"
    };
    public static string Action(OrderFulfillmentState state)=>state switch
    {
        OrderFulfillmentState.Packing=>"ثبت شروع آماده‌سازی",
        OrderFulfillmentState.Dispatched=>"ثبت ارسال واقعی",
        OrderFulfillmentState.Delivered=>"ثبت تحویل تأییدشده",
        OrderFulfillmentState.ReadyForPickup=>"ثبت آماده‌بودن برای تحویل حضوری",
        OrderFulfillmentState.Collected=>"ثبت تحویل حضوری واقعی",
        _=>"ثبت"
    };
}

// No gateway access or fulfillment simulation; this only records explicitly
// confirmed real shipment/pickup events after a durable verified purchase.
public sealed class OrderFulfillmentService(KhatoonDbContext db,TimeProvider clock,PaymentRuntime? runtime=null)
{
    internal static OrderFulfillmentState? Next(DeliveryMethodKind kind,int count)
        =>(kind,count) switch
        {
            (DeliveryMethodKind.FixedFee or DeliveryMethodKind.Pickup,0)=>OrderFulfillmentState.Packing,
            (DeliveryMethodKind.FixedFee,1)=>OrderFulfillmentState.Dispatched,
            (DeliveryMethodKind.FixedFee,2)=>OrderFulfillmentState.Delivered,
            (DeliveryMethodKind.Pickup,1)=>OrderFulfillmentState.ReadyForPickup,
            (DeliveryMethodKind.Pickup,2)=>OrderFulfillmentState.Collected,
            _=>null
        };

    // Plain text only. Persian/Latin letters, decimal digits and spaces for
    // carrier; ASCII letters/digits/hyphens for the tracking identifier.
    internal static string? CarrierText(string? value)
    {
        var s=value?.Trim();
        if(s is not {Length:>0 and <=80}||!s.Any(char.IsLetter)||
            !s.All(c=>char.IsLetterOrDigit(c)&&char.GetUnicodeCategory(c) is not UnicodeCategory.Format||c is ' ' or '-'))return null;
        return s;
    }
    internal static string? TrackingText(string? value)
    {
        var s=value??""; // canonicalize Persian and Arabic-Indic digit sets
        s=new string(s.Trim().Select(c=>c is >= '۰' and <= '۹'?(char)('0'+c-'۰'):c is >= '٠' and <= '٩'?(char)('0'+c-'٠'):c).ToArray());
        if(s is not {Length:>=4 and <=80}||!char.IsAsciiLetterOrDigit(s[0])||!char.IsAsciiLetterOrDigit(s[^1])||
            !s.All(c=>char.IsAsciiLetterOrDigit(c)||c=='-'))return null;
        return s;
    }
    private static async Task<DeliveryMethodKind?> EligibleAsync(KhatoonDbContext db,Order order,CancellationToken ct,PaymentRuntime? runtime)
    {
        if(order.IsRehearsal||order.Status!=OrderStatus.Paid||order.Items.Count==0||order.Items.Any(x=>PaymentPilot.IsTestSlug(x.ProductSlug)))return null;
        var snapshot=await db.OrderDeliverySnapshots.AsNoTracking().SingleOrDefaultAsync(x=>x.OrderId==order.Id,ct);
        if(runtime is not null&&runtime.Integrity is null||await FrozenOrderPayable.VerifiedAmountAsync(db,order,snapshot,ct,runtime?.Integrity) is not long amount)return null;
        var attempt=await db.PaymentAttempts.AsNoTracking().SingleOrDefaultAsync(x=>x.OrderId==order.Id,ct);
        if(attempt is null||attempt.Mode is not (2 or 3)||attempt.State!=PaymentAttemptState.ReceiptVerified||
            attempt.ApplicationOutcome!=PaymentApplicationOutcome.Applied||attempt.MerchantVersion is null||attempt.MerchantVersion==Guid.Empty||
            attempt.AmountIrr!=amount||attempt.Reference is not >0||!ZarinpalGateway.ValidAuthority((ZarinpalMode)attempt.Mode,attempt.Authority)||
            attempt.EvidenceUtc is not DateTime evidence||attempt.ApplicationUtc is not DateTime applied||evidence>applied||
            attempt.VerificationClaims<=0||runtime is not null&&(runtime.Integrity is not {} integrity||snapshot is null||!integrity.VerifyReceipt(attempt,snapshot.ApprovalDigest))||order.PaymentReference!=(attempt.Mode==3?"ZB-LIVE|":"ZP-LIVE|")+attempt.Reference.Value.ToString(CultureInfo.InvariantCulture))
            return null;
        if(await db.OrderStatusHistory.AsNoTracking().CountAsync(x=>x.OrderId==order.Id&&x.Actor==OrderHistoryActor.VerifiedGateway&&
            x.FromStatus==OrderStatus.Reserved&&x.ToStatus==OrderStatus.Paid&&x.RecordedUtc==applied,ct)!=1)return null;
        var reservations=await db.OrderReservations.AsNoTracking().Where(x=>x.OrderId==order.Id).ToListAsync(ct);
        if(reservations.Count==0||reservations.Any(r=>r.Status!=OrderReservationStatus.Consumed||r.CompletedUtc!=applied||r.Quantity<=0)||
            reservations.Select(r=>r.ProductVariantId).Distinct().Count()!=order.Items.Count||
            order.Items.Any(i=>reservations.Where(r=>r.ProductVariantId==i.ProductVariantId).Sum(r=>(long)r.Quantity)!=i.Quantity))return null;
        return snapshot!.Kind;
    }
    // Called only within the existing short order transaction, after
    // owner/admin scope has been established by the containing read service.
    internal static async Task<AdminFulfillmentView?> ReadAsync(KhatoonDbContext db,Order order,CancellationToken ct,PaymentRuntime? runtime=null)
    {
        if(await EligibleAsync(db,order,ct,runtime) is not DeliveryMethodKind kind)return null;
        var events=await db.OrderFulfillmentEvents.AsNoTracking().Where(x=>x.OrderId==order.Id).OrderBy(x=>x.Sequence).ToListAsync(ct);
        if(!ValidChain(kind,events))return null;
        return new(new(kind,events.Select(x=>new FulfillmentStep(x.State,x.RecordedUtc,x.Carrier,x.Tracking)).ToArray()),
            events.Select(x=>new AdminFulfillmentAudit(x.Id,x.AdministratorId,x.State,x.RecordedUtc,x.Carrier,x.Tracking)).ToArray(),Next(kind,events.Count),events.LastOrDefault()?.Id);
    }
    private static bool ValidChain(DeliveryMethodKind kind,IReadOnlyList<OrderFulfillmentEvent> events)
    {
        for(int i=0;i<events.Count;i++)
        {
            var e=events[i];
            if(e.Sequence!=i+1||e.Kind!=kind||e.State!=Next(kind,i)||e.PreviousId!=(i==0?(Guid?)null:events[i-1].Id)||
                i>0&&e.RecordedUtc<events[i-1].RecordedUtc||
                (e.State==OrderFulfillmentState.Dispatched?(CarrierText(e.Carrier)!=e.Carrier||e.Carrier is null||TrackingText(e.Tracking)!=e.Tracking||e.Tracking is null):
                    e.Carrier is not null||e.Tracking is not null))return false;
        }
        return true;
    }

    public async Task<bool> AdvanceAsync(long adminId,long orderId,Guid operation,Guid? revision,OrderFulfillmentState state,
        string? carrier,string? tracking,bool confirmed,CancellationToken ct=default)
    {
        if(adminId<=0||orderId<=0||operation==Guid.Empty||revision==Guid.Empty||!confirmed||!Enum.IsDefined(state))return false;
        if(state==OrderFulfillmentState.Dispatched)
        {
            carrier=CarrierText(carrier);tracking=TrackingText(tracking);
            if(carrier is null||tracking is null)return false;
        }
        else
        {
            if(!string.IsNullOrWhiteSpace(carrier)||!string.IsNullOrWhiteSpace(tracking))return false;
            carrier=null;tracking=null;
        }
        try
        {
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            await OrderSettingsService.LockAsync(db,ct);
            if(!await db.UserRoles.AnyAsync(x=>x.UserId==adminId&&db.Roles.Any(r=>r.Id==x.RoleId&&r.NormalizedName=="ADMINISTRATOR"),ct))return false;
            var order=await db.Orders.AsNoTracking().Include(x=>x.Items).SingleOrDefaultAsync(x=>x.Id==orderId,ct);
            if(order is null||await EligibleAsync(db,order,ct,runtime) is not DeliveryMethodKind kind)return false;
            var events=await db.OrderFulfillmentEvents.AsNoTracking().Where(x=>x.OrderId==orderId).OrderBy(x=>x.Sequence).ToListAsync(ct);
            if(!ValidChain(kind,events))return false;
            var prior=await db.OrderFulfillmentEvents.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==operation,ct);
            if(prior is not null)return prior.OrderId==orderId&&prior.AdministratorId==adminId&&prior.State==state&&prior.PreviousId==revision&&
                prior.Carrier==carrier&&prior.Tracking==tracking;
            var now=clock.GetUtcNow().UtcDateTime;
            if(now<order.ModifiedUtc||events.LastOrDefault()?.Id!=revision||Next(kind,events.Count)!=state||
                (events.LastOrDefault() is {} last&&now<last.RecordedUtc))return false;
            db.OrderFulfillmentEvents.Add(OrderFulfillmentEvent.Create(operation,orderId,adminId,(byte)(events.Count+1),kind,state,revision,carrier,tracking,now));
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return true;
        }
        catch(DbUpdateException){return false;}
        catch(SqlException){return false;}
    }
}
