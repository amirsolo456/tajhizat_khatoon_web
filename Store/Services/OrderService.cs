using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services;

public enum OrderOutcome { Saved, NotFound, Forbidden, Invalid, Conflict }
public sealed record OrderResult(OrderOutcome Outcome,string Message,string? Number=null);

public sealed class OrderService(KhatoonDbContext db,CartService cart,CartSession session,CartPriceReview prices,
    OrderCheckoutToken tokens,OrderSettingsService settings,OrderRehearsalPolicy policy,InventoryService inventory)
{
    private Task LockAsync(string key,CancellationToken ct)=>db.Database.ExecuteSqlInterpolatedAsync($@"DECLARE @result int;
        EXEC @result = sys.sp_getapplock @Resource={key}, @LockOwner='Transaction', @LockMode='Exclusive', @LockTimeout=10000;
        IF @result < 0 THROW 51004, 'Order owner lock unavailable', 1;",ct);
    public Task<bool> ActiveCustomerAsync(long customerId,CancellationToken ct)=>db.Customers.AsNoTracking().AnyAsync(c=>c.Id==customerId&&c.IsActive,ct);
    public Task<Order?> ReadAsync(long customerId,string number,CancellationToken ct)=>db.Orders.AsNoTracking()
        .Where(o=>o.CustomerId==customerId&&o.Customer.IsActive&&o.Number==number&&o.IsRehearsal).Include(o=>o.Items).SingleOrDefaultAsync(ct);
    public async Task<OrderResult> PlaceAsync(HttpContext context,string? token,string? addressKey,CancellationToken ct)
    {
        if(!policy.Enabled)return new(OrderOutcome.Forbidden,"ثبت سفارش فقط در محیط آزمایشی فعال است.");
        var owner=await session.OwnerAsync(context);
        if(owner?.CustomerId is not long id||!await ActiveCustomerAsync(id,ct))return new(OrderOutcome.Forbidden,"ابتدا وارد حساب شوید.");
        var attempt=tokens.Read(token,id);
        if(attempt is null)return new(OrderOutcome.Invalid,"درخواست ثبت سفارش منقضی یا نامعتبر است؛ صفحه را دوباره باز کنید.");
        var addressFields=(addressKey??"").Split(':',2);
        if(addressFields.Length!=2||!long.TryParse(addressFields[0],NumberStyles.None,CultureInfo.InvariantCulture,out var addressId)||addressId<=0||addressFields[1].Length!=12)
            return new(OrderOutcome.Invalid,"آدرس تحویل را انتخاب کنید.");
        try
        {
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            await settings.LockAsync(ct);await LockAsync(owner.LockKey,ct);
            await LockAsync("KhatoonCustomerAddress:"+id.ToString(CultureInfo.InvariantCulture),ct);
            if(!await ActiveCustomerAsync(id,ct))return new(OrderOutcome.Forbidden,"حساب مشتری فعال نیست.");
            var prior=await db.Orders.AsNoTracking().SingleOrDefaultAsync(o=>o.CustomerId==id&&o.OperationId==attempt.OperationId,ct);
            if(prior is not null)
            {
                if(prior.SourceAddressId!=addressId)return new(OrderOutcome.Conflict,"این درخواست قبلاً با آدرس دیگری ثبت شده است.");
                await tx.CommitAsync(ct);return new(OrderOutcome.Saved,"این درخواست قبلاً ثبت شده است.",prior.Number);
            }
            var view=await cart.ReadAsync(context,ct);
            var snapshot=CartPriceReview.Snapshot(view,view.Amounts);
            if(!view.IsCustomer||view.CartId is not long cartId||view.Lines.Count==0||view.Lines.Count>CartService.MaximumLines
                ||view.Amounts is not {} amounts||view.NeedsReview||view.MergePending||snapshot!=attempt.Snapshot||!prices.IsAcknowledged(context,view))
                return new(OrderOutcome.Conflict,"قیمت، تعداد یا موجودی تغییر کرده است. سبد خرید را دوباره بررسی کنید.");
            var address=await db.CustomerAddresses.AsNoTracking().SingleOrDefaultAsync(a=>a.Id==addressId&&a.CustomerId==id,ct);
            if(address is null)return new(OrderOutcome.NotFound,"آدرس تحویل پیدا نشد.");
            if(addressFields[1]!=Convert.ToBase64String(address.RowVersion))return new(OrderOutcome.Conflict,"آدرس تغییر کرده؛ دوباره آن را بررسی کنید.");
            var minutes=(await settings.ReadAsync(ct)).Minutes;
            if(minutes!=attempt.ReservationMinutes||minutes is <1 or >OrderSettingsService.MaximumMinutes)return new(OrderOutcome.Conflict,"مدت رزرو تغییر کرده است؛ سفارش را دوباره بررسی کنید.");
            var now=DateTime.UtcNow;
            var order=new Order{CustomerId=id,CartId=cartId,OperationId=attempt.OperationId,Number="KH-"+Guid.NewGuid().ToString("N").ToUpperInvariant(),
                IsRehearsal=true,Status=OrderStatus.Reserved,SourceAddressId=address.Id,AddressTitle=address.Title,
                RecipientName=address.RecipientName,RecipientPhone=address.RecipientPhone,Province=address.Province,City=address.City,
                AddressLine=address.AddressLine,Plaque=address.Plaque,Unit=address.Unit,PostalCode=address.PostalCode,
                RetailIrr=amounts.RetailIrr,TotalIrr=amounts.TotalIrr,DiscountIrr=amounts.DiscountIrr,PremiumIrr=amounts.PremiumIrr,
                CreatedUtc=now,ModifiedUtc=now,ExpiresUtc=now.AddMinutes(minutes)};
            foreach(var line in view.Lines)
            {
                var a=line.Amounts!;
                order.Items.Add(new OrderItem{ProductVariantId=line.VariantId,ProductName=line.Name,ProductSlug=line.Slug,
                    Sku=line.Sku,VariantLabel=line.VariantLabel,Quantity=line.Quantity,RetailUnitIrr=line.RetailIrr!.Value,
                    UnitIrr=line.UnitIrr!.Value,TotalIrr=a.TotalIrr,DiscountIrr=a.DiscountIrr,PremiumIrr=a.PremiumIrr});
            }
            db.Orders.Add(order);await db.SaveChangesAsync(ct);
            if(!await inventory.ReserveOrderAsync(order,now,ct))return new(OrderOutcome.Conflict,"موجودی کافی نیست؛ سفارش ثبت نشد.");
            var ownedCart=await db.Carts.Include(c=>c.Items).SingleAsync(c=>c.Id==cartId&&c.CustomerId==id&&c.Status==CartStatus.Active,ct);
            db.CartItems.RemoveRange(ownedCart.Items);ownedCart.ModifiedUtc=now;
            OrderHistoryWriter.Record(db,order,null,OrderHistoryIdentity.Customer(id,"سفارش آزمایشی ثبت و موجودی رزرو شد."),now);
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
            return new(OrderOutcome.Saved,"سفارش آزمایشی ثبت و موجودی موقتاً رزرو شد.",order.Number);
        }
        catch(DbUpdateException){db.ChangeTracker.Clear();return new(OrderOutcome.Conflict,"ثبت سفارش انجام نشد؛ دوباره وضعیت را بررسی کنید.");}
        catch(SqlException){db.ChangeTracker.Clear();return new(OrderOutcome.Conflict,"ثبت سفارش انجام نشد؛ دوباره وضعیت را بررسی کنید.");}
        catch(OverflowException){db.ChangeTracker.Clear();return new(OrderOutcome.Invalid,"مبلغ یا تعداد خارج از محدوده است.");}
    }
}
