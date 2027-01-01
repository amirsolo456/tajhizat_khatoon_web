using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;
using Store.Services.Payments;

namespace Store.Services;

internal sealed class DeliveryCheckoutFoundation(KhatoonDbContext db,CartService cart,CartSession session,CartPriceReview prices,
    DeliveryCheckoutToken tokens,OrderSettingsService settings,DeliveryQuoteService quotes,DeliveryMethodService delivery,InventoryService inventory,Func<KhatoonDbContext,bool> allowed,
    Func<KhatoonDbContext,CancellationToken,Task<bool>>? approvedPolicy=null,PaymentIntegrity? integrity=null,
    Func<long,CartView,bool>? allowedCart=null,Func<long,DeliveryPayableQuote,bool>? allowedQuote=null)
{
    private Task LockAsync(string key,CancellationToken ct)=>db.Database.ExecuteSqlInterpolatedAsync($@"DECLARE @result int;
        EXEC @result = sys.sp_getapplock @Resource={key}, @LockOwner='Transaction', @LockMode='Exclusive', @LockTimeout=10000;
        IF @result < 0 THROW 51004, 'Order owner lock unavailable', 1;",ct);
    public Task<bool> ActiveCustomerAsync(long customerId,CancellationToken ct)=>db.Customers.AsNoTracking().AnyAsync(c=>c.Id==customerId&&c.IsActive,ct);
    internal DeliveryCheckoutFoundation(KhatoonDbContext db,CartService cart,CartSession session,CartPriceReview prices,
        DeliveryCheckoutToken tokens,OrderSettingsService settings,DeliveryQuoteService quotes,DeliveryMethodService delivery,InventoryService inventory,
        IWebHostEnvironment environment):this(db,cart,session,prices,tokens,settings,quotes,delivery,inventory,
            c=>FixtureCheckoutAllowed(c,environment)) { }
    private static bool FixtureCheckoutAllowed(KhatoonDbContext db,IWebHostEnvironment environment)
    {
        if(!environment.IsDevelopment())return false;
        try
        {
            var c=new SqlConnectionStringBuilder(db.Database.GetConnectionString()??"");
            const string prefix="KhatoonPayableChecks_";
            return c.DataSource.Equals(@"(localdb)\MSSQLLocalDB",StringComparison.OrdinalIgnoreCase)&&
                c.IntegratedSecurity&&c.AttachDBFilename.Length==0&&c.InitialCatalog.StartsWith(prefix,StringComparison.Ordinal)&&
                Guid.TryParseExact(c.InitialCatalog[prefix.Length..],"N",out var id)&&id!=Guid.Empty;
        }
        catch(ArgumentException){return false;}
    }
    internal async Task<(DeliveryQuoteResult? Quote,string? Token)> PreviewAsync(HttpContext context,long addressId,long methodId,CancellationToken ct)
    {
        if(!allowed(db)||approvedPolicy is not null&&!await approvedPolicy(db,ct))return (null,null);
        var owner=await session.OwnerAsync(context);
        if(owner?.CustomerId is not long id||!await ActiveCustomerAsync(id,ct))return (null,null);
        var view=await cart.ReadAsync(context,ct);
        if(view.Amounts is not {} amounts||!prices.IsAcknowledged(context,view)||allowedCart is not null&&!allowedCart(id,view))return (null,null);
        var result=await quotes.ResolveOwnedAddressAsync(id,addressId,methodId,amounts.TotalIrr,ct);
        if(result is not DeliveryPayableQuote payable||allowedQuote is not null&&!allowedQuote(id,payable))return (result,null);
        var minutes=(await settings.ReadAsync(ct)).Minutes;
        return (result,tokens.Create(id,view,minutes,payable,DateTime.UtcNow));
    }
    internal async Task<OrderResult> PlaceAsync(HttpContext context,string? token,CancellationToken ct)
    {
        if(!allowed(db))return new(OrderOutcome.Forbidden,"ثبت سفارش واقعی غیرفعال است.");
        var owner=await session.OwnerAsync(context);
        if(owner?.CustomerId is not long id||!await ActiveCustomerAsync(id,ct))return new(OrderOutcome.Forbidden,"ابتدا وارد حساب شوید.");
        var attempt=tokens.Read(token,id,DateTime.UtcNow);
        if(attempt is null)return new(OrderOutcome.Invalid,"درخواست ثبت سفارش منقضی یا نامعتبر است؛ صفحه را دوباره باز کنید.");
        var addressId=attempt.AddressId;
        try
        {
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            await settings.LockAsync(ct);await LockAsync(owner.LockKey,ct);
            await LockAsync("KhatoonCustomerAddress:"+id.ToString(CultureInfo.InvariantCulture),ct);
            await delivery.LockAsync(ct);
            if(!await ActiveCustomerAsync(id,ct))return new(OrderOutcome.Forbidden,"حساب مشتری فعال نیست.");
            var prior=await db.Orders.AsNoTracking().SingleOrDefaultAsync(o=>o.CustomerId==id&&o.OperationId==attempt.OperationId,ct);
            if(prior is not null)
            {
                var frozen=await db.OrderDeliverySnapshots.AsNoTracking().SingleOrDefaultAsync(x=>x.OrderId==prior.Id,ct);
                if(prior.IsRehearsal||prior.SourceAddressId!=addressId||frozen is null||!frozen.MatchesApproval(attempt)||
                   (integrity is null?frozen.ApprovalDigest!=attempt.Digest():!integrity.VerifyOrder(prior,frozen,
                       await db.OrderItems.AsNoTracking().Where(i=>i.OrderId==prior.Id).ToArrayAsync(ct)))||
                   FrozenOrderPayable.Resolve(prior,frozen)!=attempt.PayableIrr)
                    return new(OrderOutcome.Conflict,"درخواست قبلی با اطلاعات تأییدشده مطابقت ندارد.");
                await tx.CommitAsync(ct);return new(OrderOutcome.Saved,"این درخواست قبلاً ثبت شده است.",prior.Number);
            }
            if(approvedPolicy is not null&&!await approvedPolicy(db,ct))
                return new(OrderOutcome.Conflict,"قیمت یا تعرفه ارسال نیاز به تأیید مجدد دارد؛ پرداخت انجام نشد.");
            var view=await cart.ReadAsync(context,ct);
            if(allowedCart is not null&&!allowedCart(id,view))return new(OrderOutcome.Forbidden,"ثبت سفارش فقط برای خرید مجاز آزمایشی فعال است.");
            var snapshot=OrderCheckoutToken.Snapshot(view);
            if(!view.IsCustomer||view.CartId is not long cartId||view.Lines.Count==0||view.Lines.Count>CartService.MaximumLines
                ||view.Amounts is not {} amounts||view.NeedsReview||view.MergePending||snapshot!=attempt.CartSnapshot||!prices.IsAcknowledged(context,view))
                return new(OrderOutcome.Conflict,"اطلاعات سبد، قیمت یا موجودی تغییر کرده است. سبد خرید را دوباره بررسی کنید.");
            var address=await db.CustomerAddresses.AsNoTracking().SingleOrDefaultAsync(a=>a.Id==addressId&&a.CustomerId==id,ct);
            if(address is null)return new(OrderOutcome.NotFound,"آدرس تحویل پیدا نشد.");
            if(attempt.AddressRevision!=Convert.ToBase64String(address.RowVersion))return new(OrderOutcome.Conflict,"آدرس تغییر کرده؛ دوباره آن را بررسی کنید.");
            var minutes=(await settings.ReadAsync(ct)).Minutes;
            if(minutes!=attempt.ReservationMinutes||minutes is <1 or >OrderSettingsService.MaximumMinutes)return new(OrderOutcome.Conflict,"مدت رزرو تغییر کرده است؛ سفارش را دوباره بررسی کنید.");
            var quote=await quotes.ResolveOwnedAddressAsync(id,addressId,attempt.MethodId,amounts.TotalIrr,ct);
            var now=DateTime.UtcNow;
            if(quote is not DeliveryPayableQuote payable||!attempt.ValidAt(now)||!attempt.Matches(payable)||allowedQuote is not null&&!allowedQuote(id,payable))
                return new(OrderOutcome.Conflict,"هزینه یا شرایط ارسال تغییر کرده؛ دوباره بررسی کنید.");
            var order=new Order{CustomerId=id,CartId=cartId,OperationId=attempt.OperationId,Number="KH-"+Guid.NewGuid().ToString("N").ToUpperInvariant(),
                IsRehearsal=false,Status=OrderStatus.Reserved,SourceAddressId=address.Id,AddressTitle=address.Title,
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
            db.OrderDeliverySnapshots.Add(OrderDeliverySnapshot.Create(order,attempt,now,integrity));
            if(!await inventory.ReserveOrderAsync(order,now,ct))return new(OrderOutcome.Conflict,"موجودی کافی نیست؛ سفارش ثبت نشد.");
            var ownedCart=await db.Carts.Include(c=>c.Items).SingleAsync(c=>c.Id==cartId&&c.CustomerId==id&&c.Status==CartStatus.Active,ct);
            db.CartItems.RemoveRange(ownedCart.Items);CartService.Touch(db,ownedCart,now);
            OrderHistoryWriter.Record(db,order,null,OrderHistoryIdentity.Customer(id,"سفارش با مبلغ ثابت و هزینه ارسال ثبت و موجودی رزرو شد."),now);
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
            return new(OrderOutcome.Saved,"سفارش رزرو شد؛ پرداخت هنوز تأیید نشده است.",order.Number);
        }
        catch(DbUpdateException){return new(OrderOutcome.Conflict,"ثبت سفارش انجام نشد؛ دوباره وضعیت را بررسی کنید.");}
        catch(SqlException){return new(OrderOutcome.Conflict,"ثبت سفارش انجام نشد؛ دوباره وضعیت را بررسی کنید.");}
        catch(OverflowException){return new(OrderOutcome.Invalid,"مبلغ یا تعداد خارج از محدوده است.");}
        finally{db.ChangeTracker.Clear();}
    }
}
