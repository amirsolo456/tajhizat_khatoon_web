using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;
using Store.Services.Payments;

namespace Store.Services;

public enum CartChange { Add, Set, Increase, Decrease, Remove }
public sealed record CartResult(bool Succeeded,string Message);
public sealed record CartMergeResult(bool Succeeded,string? Message=null);
public sealed record CartLine(long VariantId,string Slug,string Name,string Sku,string VariantLabel,string? ImageUrl,string ImageAlt,int Quantity,long? UnitIrr,long AvailableQuantity,bool Eligible,long? RetailIrr=null,int MinimumOrderQuantity=1)
{
    public CartAmounts? Amounts=>Eligible&&MinimumOrderQuantity>0&&Quantity>=MinimumOrderQuantity?PricingService.CartLineAmounts(RetailIrr,UnitIrr,Quantity):null;
    public bool NeedsReview=>!Eligible||MinimumOrderQuantity<1||Quantity<MinimumOrderQuantity||Quantity>AvailableQuantity;
}
public sealed record CartView(IReadOnlyList<CartLine> Lines,bool IsCustomer,bool MergePending,long? CartId=null,string? Revision=null)
{
    public long Count=>Lines.Sum(x=>(long)x.Quantity);
    public bool NeedsReview=>Lines.Any(x=>x.NeedsReview);
    public CartAmounts? Amounts=>PricingService.CartTotal(Lines.Select(x=>x.Amounts));
}

public sealed class CartService(KhatoonDbContext db,CartSession session,InventoryService inventory,PricingService pricing,PaymentRuntime? runtime=null)
{
    public const int MaximumLines=100;
    private IQueryable<Cart> Owned(CartOwner owner)
    {
        if(owner.CustomerId is long customerId)return db.Carts.Where(c=>c.CustomerId==customerId);
        var hash=owner.Guest!.Hash;
        return db.Carts.Where(c=>c.GuestTokenHash==hash);
    }
    private IQueryable<Cart> Active(CartOwner owner,DateTime now)=>Owned(owner).Where(c=>c.Status==CartStatus.Active&&(c.ExpiresUtc==null||c.ExpiresUtc>now));
    private Task LockAsync(string key,CancellationToken ct)=>db.Database.ExecuteSqlInterpolatedAsync($@"DECLARE @result int;
        EXEC @result = sys.sp_getapplock @Resource={key}, @LockOwner='Transaction', @LockMode='Exclusive', @LockTimeout=5000;
        IF @result < 0 THROW 51002, 'Cart lock unavailable', 1;",ct);
    private static Cart NewCart(CartOwner owner,DateTime now)=>new(){CustomerId=owner.CustomerId,GuestTokenHash=owner.Guest?.Hash,ExpiresUtc=owner.Guest?.ExpiresUtc,CreatedUtc=now,ModifiedUtc=now};
    // Force an UPDATE on an existing row even when the clock's resolution
    // produces the same timestamp; SQL rowversion advances on every mutation.
    internal static void Touch(KhatoonDbContext db,Cart cart,DateTime now)
    {
        cart.ModifiedUtc=now;
        if(db.Entry(cart).State!=EntityState.Added)db.Entry(cart).Property(x=>x.ModifiedUtc).IsModified=true;
    }


    public async Task<long> CountAsync(HttpContext context,CancellationToken ct)
    {
        var owner=await session.OwnerAsync(context);if(owner is null)return 0;
        return await Active(owner,DateTime.UtcNow).AsNoTracking().SelectMany(c=>c.Items).SumAsync(i=>(long?)i.Quantity,ct)??0;
    }

    public async Task<CartView> ReadAsync(HttpContext context,CancellationToken ct)
    {
        var owner=await session.OwnerAsync(context);if(owner is null)return new([],false,false);
        var now=DateTime.UtcNow;
        var pending=owner.CustomerId.HasValue&&session.ReadGuest(context) is {} guest&&await Active(new(null,guest),now).AsNoTracking().AnyAsync(c=>c.Items.Any(),ct);
        // The rowversion identifies this exact cart generation. The checkout
        // transaction re-reads both the generation and all displayed lines.
        var cart=await Active(owner,now).AsNoTracking().Select(c=>new{c.Id,c.RowVersion}).SingleOrDefaultAsync(ct);
        if(cart is null)return new([],owner.CustomerId.HasValue,pending);
        var items=await db.CartItems.AsNoTracking().Where(i=>i.CartId==cart.Id)
            .Include(i=>i.Variant).ThenInclude(v=>v.Product).ThenInclude(p=>p.Images.Where(x=>x.IsFeatured&&x.IsActive&&!x.IsArchived).OrderBy(x=>x.Id).Take(1))
            .Include(i=>i.Variant).ThenInclude(v=>v.PriceTiers.Where(x=>x.IsActive&&!x.IsArchived))
            .Include(i=>i.Variant).ThenInclude(v=>v.AttributeValues).ThenInclude(a=>a.AttributeValue).ThenInclude(a=>a.Definition)
            .AsSplitQuery().OrderBy(i=>i.CreatedUtc).ThenBy(i=>i.ProductVariantId).ToListAsync(ct);
        var stock=await inventory.AvailabilityAsync(items.Select(i=>i.ProductVariantId),ct);
        var lines=items.Select(i=>
        {
            var variant=i.Variant;var product=variant.Product;var available=stock.GetValueOrDefault(variant.Id);
            var eligible=available?.Eligible==true&&(!PaymentPilot.IsTestSlug(product.Slug)||
                runtime?.Pilot is {} pilot&&pilot.Visible(owner.CustomerId,product.Slug)&&pilot.VariantId==variant.Id);
            var attributes=variant.AttributeValues.Where(a=>a.AttributeValue.IsActive&&!a.AttributeValue.IsArchived&&a.AttributeValue.Definition.IsActive&&!a.AttributeValue.Definition.IsArchived)
                .OrderBy(a=>a.AttributeValue.Definition.Name).ThenBy(a=>a.AttributeValue.Value).Select(a=>a.AttributeValue.Definition.Name+": "+a.AttributeValue.Value);
            var label=string.Join(" · ",new[]{variant.Model,variant.Color,variant.Capacity,variant.Power,variant.Size}.Where(x=>!string.IsNullOrWhiteSpace(x)).Concat(attributes));
            var minimum=available?.MinimumOrderQuantity??product.MinimumOrderQuantity;
            var image=product.Images.FirstOrDefault(x=>MediaStorage.IsReference(x.FileReference));
            return new CartLine(variant.Id,product.Slug,product.PersianName,variant.Sku,label,eligible&&image is not null?MediaStorage.PublicUrl(image.DerivativeReference)??MediaStorage.PublicUrl(image.FileReference):null,
                string.IsNullOrWhiteSpace(image?.AlternativeText)?product.PersianName:image.AlternativeText, i.Quantity,eligible&&i.Quantity>=minimum?pricing.SelectPriceIrr(variant,i.Quantity,now):null,eligible?available!.AvailableQuantity:0,eligible,eligible&&minimum>0?pricing.SelectPriceIrr(variant,minimum,now):null,minimum);
        }).ToList();
        return new(lines,owner.CustomerId.HasValue,pending,cart.Id,Convert.ToBase64String(cart.RowVersion));
    }

    public async Task<CartResult> ChangeAsync(HttpContext context,CartChange change,long variantId,int quantity,CancellationToken ct,string? productSlug=null)
    {
        if(variantId<=0||(change is CartChange.Add or CartChange.Set)&&quantity<=0)return new(false,"تعداد یا تنوع محصول معتبر نیست.");
        var owner=await session.OwnerAsync(context);
        if(owner is null&&change!=CartChange.Add)return new(false,"سبد خرید خالی است.");
        var issueGuest=owner is null;
        owner??=new(null,CartSession.NewGuest());
        try
        {
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted,ct);
            await LockAsync(owner.LockKey,ct);
            var now=DateTime.UtcNow;
            var cart=await Active(owner,now).Include(c=>c.Items).SingleOrDefaultAsync(ct);
            if(cart is null&&change!=CartChange.Add)return new(false,"این کالا در سبد خرید شما نیست.");
            var item=cart?.Items.SingleOrDefault(i=>i.ProductVariantId==variantId);
            if(change!=CartChange.Add&&item is null)return new(false,"این کالا در سبد خرید شما نیست.");
            var old=item?.Quantity??0;
            var target=change switch {CartChange.Add=>(long)old+quantity,CartChange.Set=>quantity,CartChange.Increase=>(long)old+1,CartChange.Decrease=>old-1,CartChange.Remove=>0,_=>-1};
            if(target<0||target>int.MaxValue)return new(false,"تعداد خارج از محدوده مجاز است.");
            // No stock movement. Every nonzero result must meet the current minimum; explicit removal is always allowed.
            var availability=target>0?(await inventory.AvailabilityAsync([variantId],ct)).GetValueOrDefault(variantId):null;
            if(target>0&&(availability is null||availability.MinimumOrderQuantity<1||target<availability.MinimumOrderQuantity))
                return new(false,availability is null?"تنوع محصول معتبر نیست.":"حداقل تعداد سفارش "+CatalogRules.PersianDigits(availability.MinimumOrderQuantity.ToString(System.Globalization.CultureInfo.InvariantCulture))+" عدد است؛ تعداد را اصلاح یا کالا را حذف کنید.");
            if(target>old||change==CartChange.Add)
            {
                if(availability is null||!availability.Eligible||(change==CartChange.Add&&productSlug!=availability.ProductSlug))return new(false,"این تنوع محصول قابل فروش نیست.");
                if(PaymentPilot.IsTestSlug(availability.ProductSlug)&&(runtime?.Pilot is not {} pilot||!pilot.Visible(owner.CustomerId,availability.ProductSlug)||variantId!=pilot.VariantId||target>PaymentPilot.MaximumQuantity))
                    return new(false,"این محصول آزمایشی برای این حساب یا تعداد در دسترس نیست.");
                if(target>availability.AvailableQuantity)return new(false,"موجودی قابل فروش برای تعداد درخواستی کافی نیست.");
            }
            if(item is null&&(cart?.Items.Count??0)>=MaximumLines)return new(false,"حداکثر ۱۰۰ تنوع در یک سبد خرید مجاز است.");
            if(cart is null)
            {
                // A previously expired or merged browser token cannot resurrect its old cart.
                if(owner.Guest is not null&&await Owned(owner).AnyAsync(ct))
                {
                    var existing=await Owned(owner).Where(c=>c.Status==CartStatus.Active).SingleOrDefaultAsync(ct);
                    if(existing is not null){existing.Status=CartStatus.Expired;existing.ModifiedUtc=now;}
                    owner=new(null,CartSession.NewGuest());issueGuest=true;
                }
                cart=NewCart(owner,now);db.Carts.Add(cart);
            }
            if(target==0&&item is not null)db.CartItems.Remove(item);
            else if(item is not null){item.Quantity=(int)target;item.ModifiedUtc=now;}
            else cart.Items.Add(new CartItem{Cart=cart,ProductVariantId=variantId,Quantity=(int)target,CreatedUtc=now,ModifiedUtc=now});
            Touch(db,cart,now);await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
            if(issueGuest&&owner.Guest is not null)session.WriteGuest(context,owner.Guest);
            return new(true,target==0?"کالا از سبد حذف شد.":change==CartChange.Add?"کالا به سبد خرید اضافه شد.":"تعداد به‌روز شد.");
        }
        catch(DbUpdateException){return new(false,"سبد خرید همزمان تغییر کرده است؛ دوباره تلاش کنید.");}
        catch(SqlException){return new(false,"به‌روزرسانی سبد انجام نشد؛ دوباره تلاش کنید.");}
    }

    // Called only after verified OTP or for the authenticated customer. Source is the protected guest cookie.
    // Both owner locks are acquired in lexical order; sum duplicate SKUs once. Old cart is never reused.
    public async Task<CartMergeResult> MergeGuestAsync(HttpContext context,long customerId,CancellationToken ct)
    {
        var guest=session.ReadGuest(context);if(guest is null)return new(true);
        var guestOwner=new CartOwner(null,guest);var customerOwner=new CartOwner(customerId,null);
        try
        {
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted,ct);
            foreach(var key in new[]{guestOwner.LockKey,customerOwner.LockKey}.OrderBy(x=>x,StringComparer.Ordinal))await LockAsync(key,ct);
            var now=DateTime.UtcNow;
            var source=await Active(guestOwner,now).Include(c=>c.Items).SingleOrDefaultAsync(ct);
            if(source is null||source.Items.Count==0){await tx.CommitAsync(ct);session.ClearGuest(context);return new(true);}
            var target=await Active(customerOwner,now).Include(c=>c.Items).SingleOrDefaultAsync(ct);
            var combined=(target?.Items.Select(i=>i.ProductVariantId)??Enumerable.Empty<long>()).Union(source.Items.Select(i=>i.ProductVariantId)).Count();
            if(combined>MaximumLines||source.Items.Any(i=>(long)i.Quantity+(target?.Items.SingleOrDefault(x=>x.ProductVariantId==i.ProductVariantId)?.Quantity??0)>int.MaxValue))
                return new(false,"سبد مهمان حفظ شد؛ ابتدا تعداد اقلام سبد حساب یا مهمان را کاهش دهید و دوباره ادغام کنید.");
            if(target is null){target=NewCart(customerOwner,now);db.Carts.Add(target);}
            foreach(var line in source.Items)
            {
                var existing=target.Items.SingleOrDefault(i=>i.ProductVariantId==line.ProductVariantId);
                if(existing is null)target.Items.Add(new CartItem{Cart=target,ProductVariantId=line.ProductVariantId,Quantity=line.Quantity,CreatedUtc=now,ModifiedUtc=now});
                else{existing.Quantity+=line.Quantity;existing.ModifiedUtc=now;}
            }
            Touch(db,target,now);source.Status=CartStatus.Merged;Touch(db,source,now);
            // No stock reservation. Retain stale/over-stock or under-minimum quantities and explicitly warn the customer.
            var stock=await inventory.AvailabilityAsync(target.Items.Select(i=>i.ProductVariantId),ct);
            var review=target.Items.Any(i=>!stock.TryGetValue(i.ProductVariantId,out var v)||!v.Eligible||v.MinimumOrderQuantity<1||i.Quantity<v.MinimumOrderQuantity||i.Quantity>v.AvailableQuantity);
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);session.ClearGuest(context);
            return new(true,review?"سبد مهمان ادغام شد؛ برخی اقلام نیاز به اصلاح حداقل سفارش یا موجودی دارند.":"سبد مهمان با سبد حساب شما ادغام شد.");
        }
        catch(DbUpdateException){return new(false,"سبد مهمان حفظ شد؛ از صفحه سبد خرید دوباره ادغام کنید.");}
        catch(SqlException){return new(false,"سبد مهمان حفظ شد؛ از صفحه سبد خرید دوباره ادغام کنید.");}
    }
}
