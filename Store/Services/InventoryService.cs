using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services;

public sealed class InventoryAdjustment
{
    public Guid OperationId { get; set; }
    public string? ExpectedVersion { get; set; }
    public string Kind { get; set; } = "Intake";
    public long Quantity { get; set; }
    public string Reason { get; set; } = "";
}
public sealed record InventoryResult(bool Succeeded,string Message,long? MovementId=null,bool Duplicate=false);
public sealed record VariantAvailability(long VariantId,string ProductSlug,bool Eligible,long AvailableQuantity,int MinimumOrderQuantity=1);
public sealed record StockSnapshot(long Physical,long Reserved,string? Version,bool Eligible)
{
    public long Available => Physical-Reserved;
}

/// <summary>Single application boundary for stock movements. SQL rowversion and transactional pair locks protect existing and first balances.</summary>
public sealed class InventoryService(KhatoonDbContext db)
{
    // Authoritative read-only saleable stock projection. A cart does not reserve or mutate inventory.
    public async Task<IReadOnlyDictionary<long,VariantAvailability>> AvailabilityAsync(IEnumerable<long> variantIds,CancellationToken ct=default)
    {
        var ids=variantIds.Distinct().ToArray();
        if(ids.Length==0)return new Dictionary<long,VariantAvailability>();
        var rows=await db.ProductVariants.AsNoTracking().Where(v=>ids.Contains(v.Id))
            .Select(v=>new VariantAvailability(v.Id,v.Product.Slug,v.IsActive&&!v.IsArchived&&v.RetailPriceIrr>0&&
                v.Product.IsPublished&&v.Product.IsActive&&!v.Product.IsArchived&&
                v.Product.ProductCategories.Any(c=>c.Category.IsActive&&!c.Category.IsArchived),
                v.InventoryBalances.Where(i=>i.IsActive&&!i.IsArchived&&i.Warehouse.IsActive&&!i.Warehouse.IsArchived)
                    .Sum(i=>(long?)(i.OnHandQuantity-i.ReservedQuantity))??0,v.Product.MinimumOrderQuantity)).ToListAsync(ct);
        return rows.ToDictionary(v=>v.VariantId);
    }

    // Order stock changes share the exact same per-pair locks and database
    // transaction as manual stock adjustments. The caller owns commit/rollback.
    private async Task LockOrderPairsAsync(IEnumerable<(long Variant,long Warehouse)> pairs,CancellationToken ct)
    {
        if(db.Database.CurrentTransaction is null)throw new InvalidOperationException("Order inventory requires a transaction.");
        foreach(var pair in pairs.Distinct().OrderBy(x=>x.Variant).ThenBy(x=>x.Warehouse))
        {
            var resource=$"KhatoonInventory:{pair.Variant}:{pair.Warehouse}";
            await db.Database.ExecuteSqlInterpolatedAsync($@"DECLARE @result int;
                EXEC @result = sys.sp_getapplock @Resource={resource}, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000;
                IF @result < 0 THROW 51001, 'Order inventory lock unavailable', 1;",ct);
        }
    }

    // Existing legacy reserved stock may exceed order holds, but never consume or
    // add to a balance whose recorded held orders already exceed its reservation.
    private async Task<Dictionary<(long Variant,long Warehouse),long>> HeldTotalsAsync(IEnumerable<long> variants,CancellationToken ct)
    {
        var ids=variants.Distinct().ToArray();
        var rows=await db.OrderReservations.AsNoTracking().Where(r=>ids.Contains(r.ProductVariantId)&&r.Status==OrderReservationStatus.Held)
            .GroupBy(r=>new{r.ProductVariantId,r.WarehouseId})
            .Select(g=>new{g.Key.ProductVariantId,g.Key.WarehouseId,Quantity=g.Sum(r=>(long)r.Quantity)}).ToListAsync(ct);
        return rows.ToDictionary(r=>(r.ProductVariantId,r.WarehouseId),r=>r.Quantity);
    }

    internal async Task<bool> ReserveOrderAsync(Order order,DateTime now,CancellationToken ct)
    {
        var ids=order.Items.Select(i=>i.ProductVariantId).ToArray();
        // New reservations only; never revalidate current sales rules when settling or releasing existing frozen orders.
        var minimums=await db.ProductVariants.AsNoTracking().Where(v=>ids.Contains(v.Id)).Select(v=>new{v.Id,v.Product.MinimumOrderQuantity}).ToDictionaryAsync(v=>v.Id,v=>v.MinimumOrderQuantity,ct);
        if(order.Items.Any(i=>!minimums.TryGetValue(i.ProductVariantId,out var min)||min<1||i.Quantity<min))return false;
        var candidates=await db.InventoryBalances.AsNoTracking().Where(b=>ids.Contains(b.ProductVariantId)&&b.IsActive&&!b.IsArchived
            &&b.Warehouse.IsActive&&!b.Warehouse.IsArchived).Select(b=>new{b.ProductVariantId,b.WarehouseId}).ToListAsync(ct);
        await LockOrderPairsAsync(candidates.Select(b=>(b.ProductVariantId,b.WarehouseId)),ct);
        var balances=await db.InventoryBalances.Where(b=>ids.Contains(b.ProductVariantId)&&b.IsActive&&!b.IsArchived
            &&b.Warehouse.IsActive&&!b.Warehouse.IsArchived).OrderBy(b=>b.ProductVariantId).ThenBy(b=>b.WarehouseId).ToListAsync(ct);
        var allowed=candidates.Select(b=>(b.ProductVariantId,b.WarehouseId)).ToHashSet();
        var heldTotals=await HeldTotalsAsync(ids,ct);
        // Build and validate every allocation before modifying tracked balances.
        if(balances.Any(b=>allowed.Contains((b.ProductVariantId,b.WarehouseId))&&
            b.ReservedQuantity<heldTotals.GetValueOrDefault((b.ProductVariantId,b.WarehouseId))))return false;
        var plan=new List<(InventoryBalance Balance,int Quantity)>();
        foreach(var item in order.Items.OrderBy(i=>i.ProductVariantId))
        {
            var remaining=item.Quantity;
            foreach(var balance in balances.Where(b=>b.ProductVariantId==item.ProductVariantId&&allowed.Contains((b.ProductVariantId,b.WarehouseId))))
            {
                var take=(int)Math.Min(remaining,balance.OnHandQuantity-balance.ReservedQuantity);
                if(take<=0)continue;
                plan.Add((balance,take));remaining-=take;if(remaining==0)break;
            }
            if(remaining!=0)return false;
        }
        foreach(var (balance,take) in plan)
        {
            balance.ReservedQuantity=checked(balance.ReservedQuantity+take);
            db.OrderReservations.Add(new OrderReservation{OrderId=order.Id,ProductVariantId=balance.ProductVariantId,
                WarehouseId=balance.WarehouseId,Quantity=take,Status=OrderReservationStatus.Held,CreatedUtc=now});
        }
        return true;
    }

    private async Task<List<(OrderReservation Reservation,InventoryBalance Balance)>?> ReservationPlanAsync(Order order,CancellationToken ct)
    {
        var reservations=await db.OrderReservations.Where(r=>r.OrderId==order.Id).OrderBy(r=>r.ProductVariantId).ThenBy(r=>r.WarehouseId).ToListAsync(ct);
        if(reservations.Count==0||reservations.Any(r=>r.Status!=OrderReservationStatus.Held||r.Quantity<=0)
            ||reservations.Select(r=>r.ProductVariantId).Distinct().Count()!=order.Items.Count
            ||order.Items.Any(i=>reservations.Where(r=>r.ProductVariantId==i.ProductVariantId).Sum(r=>(long)r.Quantity)!=i.Quantity))return null;
        await LockOrderPairsAsync(reservations.Select(r=>(r.ProductVariantId,r.WarehouseId)),ct);
        var heldTotals=await HeldTotalsAsync(reservations.Select(r=>r.ProductVariantId),ct);
        var plan=new List<(OrderReservation Reservation,InventoryBalance Balance)>();
        foreach(var r in reservations)
        {
            var balance=await db.InventoryBalances.SingleOrDefaultAsync(b=>b.ProductVariantId==r.ProductVariantId&&b.WarehouseId==r.WarehouseId,ct);
            if(balance is null||balance.ReservedQuantity<r.Quantity||balance.OnHandQuantity<r.Quantity||
                balance.ReservedQuantity<heldTotals.GetValueOrDefault((r.ProductVariantId,r.WarehouseId)))return null;
            plan.Add((r,balance));
        }
        return plan;
    }

    internal async Task<bool> ValidateOrderReservationsAsync(Order order,CancellationToken ct)
        =>await ReservationPlanAsync(order,ct) is not null;

    internal async Task<bool> CompleteOrderReservationsAsync(Order order,bool consume,DateTime now,CancellationToken ct)
    {
        var plan=await ReservationPlanAsync(order,ct);
        if(plan is null)return false;
        foreach(var (r,balance) in plan)
        {
            balance.ReservedQuantity-=r.Quantity;
            if(consume)
            {
                balance.OnHandQuantity-=r.Quantity;
                db.InventoryTransactions.Add(new InventoryTransaction{ProductVariantId=r.ProductVariantId,WarehouseId=r.WarehouseId,
                    QuantityDelta=-r.Quantity,TransactionType="OrderSale",Reference="008D|"+order.Number,CreatedUtc=now});
            }
            r.Status=consume?OrderReservationStatus.Consumed:OrderReservationStatus.Released;
            r.CompletedUtc=now;
        }
        return true;
    }

    public static string KindLabel(string kind)=>kind switch {"Intake"=>"ورود کالا","Reduction"=>"خروج کالا","Adjustment"=>"اصلاح موجودی","OrderSale"=>"خروج سفارش",_=>"گردش ثبت‌شده"};
    public static string MovementReason(string? reference)
    {
        if(reference is null)return "—";
        var parts=reference.Split('|',4);
        return parts.Length==4&&parts[0]=="006D"&&Guid.TryParseExact(parts[1],"N",out _)?parts[3]:reference;
    }
    public static string? MovementOperator(string? reference)
    {
        var parts=reference?.Split('|',4);
        return parts is {Length:4}&&parts[0]=="006D"&&Guid.TryParseExact(parts[1],"N",out _)?parts[2]:null;
    }
    public async Task<InventoryResult> ApplyAsync(long variantId,long warehouseId,InventoryAdjustment input,string operatorId,CancellationToken ct=default)
    {
        if(input.OperationId==Guid.Empty)return new(false,"شناسه عملیات معتبر نیست. صفحه را دوباره باز کنید.");
        if(input.Kind is not ("Intake" or "Reduction" or "Adjustment"))return new(false,"نوع گردش معتبر نیست.");
        if(input.Quantity==0||((input.Kind is "Intake" or "Reduction")&&input.Quantity<0))return new(false,"تعداد ورود و خروج باید مثبت، و مقدار اصلاح غیر صفر باشد.");
        var reason=input.Reason?.Trim();
        if(string.IsNullOrWhiteSpace(reason)||reason.Length>1000)return new(false,"دلیل گردش ضروری و حداکثر ۱۰۰۰ نویسه است.");
        if(string.IsNullOrWhiteSpace(operatorId)||operatorId.Length>100||operatorId.Contains('|'))return new(false,"کاربر ثبت‌کننده معتبر نیست.");
        byte[]? expected=null;
        if(!string.IsNullOrWhiteSpace(input.ExpectedVersion))
        {
            try{expected=Convert.FromBase64String(input.ExpectedVersion);if(expected.Length!=8)return new(false,"نسخه موجودی معتبر نیست.");}
            catch(FormatException){return new(false,"نسخه موجودی معتبر نیست.");}
        }
        var delta=input.Kind=="Reduction"?-input.Quantity:input.Quantity;
        var prefix=$"006D|{input.OperationId:N}|";var reference=prefix+operatorId+"|"+reason;
        try
        {
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            // Match order placement/lifecycle lock order (global reservation,
            // then exact pair). Otherwise a manual adjustment can hold a pair
            // while checkout already holds serializable balance read locks.
            await OrderSettingsService.LockAsync(db,ct);
            // Serialize adjustments to the exact variant/warehouse pair, including creation of the first row.
            // Database-scoped lock requires no schema migration and ends with the transaction.
            var resource=$"KhatoonInventory:{variantId}:{warehouseId}";
            await db.Database.ExecuteSqlInterpolatedAsync($@"DECLARE @result int;
                EXEC @result = sys.sp_getapplock @Resource={resource}, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000;
                IF @result < 0 THROW 51001, 'Inventory adjustment lock unavailable', 1;",ct);
            // Look up a prior receipt before validating rowversion: retries of a committed request are successful no-ops.
            var previous=await db.InventoryTransactions.AsNoTracking().Where(x=>x.ProductVariantId==variantId&&x.WarehouseId==warehouseId&&x.Reference!=null&&x.Reference.StartsWith(prefix)).OrderBy(x=>x.Id).FirstOrDefaultAsync(ct);
            if(previous is not null)
            {
                if(previous.QuantityDelta!=delta||previous.TransactionType!=input.Kind||previous.Reference!=reference)return new(false,"این شناسه قبلاً برای اطلاعات دیگری ثبت شده است.");
                await tx.CommitAsync(ct);return new(true,"این گردش قبلاً ثبت شده است؛ موجودی دوباره تغییر نکرد.",previous.Id,true);
            }
            var variant=await db.ProductVariants.AsNoTracking().Where(v=>v.Id==variantId).Select(v=>new{v.IsArchived,ProductArchived=v.Product.IsArchived}).SingleOrDefaultAsync(ct);
            var warehouse=await db.Warehouses.AsNoTracking().SingleOrDefaultAsync(w=>w.Id==warehouseId,ct);
            if(variant is null||warehouse is null)return new(false,"کالا یا انبار پیدا نشد.");
            // Legacy inactive/archived records may be drained, but must never receive new physical stock.
            if(delta>0&&(variant.IsArchived||variant.ProductArchived||warehouse.IsArchived||!warehouse.IsActive))return new(false,"ورود به کالای بایگانی‌شده یا انبار غیرفعال مجاز نیست.");
            var balance=await db.InventoryBalances.SingleOrDefaultAsync(x=>x.ProductVariantId==variantId&&x.WarehouseId==warehouseId,ct);
            if(balance is null)
            {
                if(expected is not null)return new(false,"موجودی تغییر کرده است. صفحه را دوباره باز کنید.");
                if(delta<0)return new(false,"برای موجودی ثبت‌نشده کاهش موجودی مجاز نیست.");
                balance=new InventoryBalance{ProductVariantId=variantId,WarehouseId=warehouseId,OnHandQuantity=delta};db.InventoryBalances.Add(balance);
            }
            else
            {
                if(expected is null||!expected.SequenceEqual(balance.RowVersion))return new(false,"موجودی همزمان تغییر کرده است. صفحه را دوباره باز کنید.");
                var heldTotals=await HeldTotalsAsync([variantId],ct);
                if(balance.ReservedQuantity<heldTotals.GetValueOrDefault((variantId,warehouseId)))
                    return new(false,"مجموع رزرو سفارش‌ها با موجودی مطابقت ندارد؛ نیاز به بررسی دارد.");
                if(delta>0&&(balance.IsArchived||!balance.IsActive))return new(false,"ورود به رکورد موجودی غیرفعال مجاز نیست.");
                long next;try{next=checked(balance.OnHandQuantity+delta);}catch(OverflowException){return new(false,"تعداد خارج از محدوده مجاز است.");}
                if(next<0||next<balance.ReservedQuantity)return new(false,"موجودی فیزیکی نمی‌تواند منفی یا کمتر از موجودی رزروشده شود.");
                balance.OnHandQuantity=next;
            }
            var movement=new InventoryTransaction{ProductVariantId=variantId,WarehouseId=warehouseId,QuantityDelta=delta,TransactionType=input.Kind,Reference=reference};
            db.InventoryTransactions.Add(movement);
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return new(true,"گردش موجودی ثبت شد.",movement.Id);
        }
        catch(DbUpdateConcurrencyException){return new(false,"موجودی همزمان تغییر کرده است. صفحه را دوباره باز کنید.");}
        catch(DbUpdateException){return new(false,"ثبت گردش انجام نشد. موجودی را تازه‌سازی و دوباره بررسی کنید.");}
        catch(SqlException){return new(false,"ثبت گردش انجام نشد. درخواست را با همان شناسه دوباره بررسی کنید.");}
    }
}
