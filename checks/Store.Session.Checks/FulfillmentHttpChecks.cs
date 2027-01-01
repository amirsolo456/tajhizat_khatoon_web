using System.Net;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using Store.Data;

internal static class FulfillmentHttpChecks
{
    internal sealed record Fixture(long OrderId,string Number,string Authority);
    internal static async Task<Fixture> SeedAsync(KhatoonDbContext db,Customer owner,long adminId)
    {
        // This is a deliberately synthetic receipt in the private session-test
        // database only. Never expose a way to seed it in a running Store.
        var c=new SqlConnectionStringBuilder(db.Database.GetConnectionString());
        const string prefix="KhatoonSessionChecks_";
        if(!c.DataSource.Equals(@"(localdb)\MSSQLLocalDB",StringComparison.OrdinalIgnoreCase)||
            !c.InitialCatalog.StartsWith(prefix,StringComparison.Ordinal)||!Guid.TryParseExact(c.InitialCatalog[prefix.Length..],"N",out _))
            throw new InvalidOperationException("Disposable session database required.");
        var now=DateTime.UtcNow.AddSeconds(-10);
        var product=new Product{PersianName="Synthetic session fixture",Slug="session-fulfillment",IsPublished=true};
        var warehouse=new Warehouse{Name="Fixture",Code="SESSION-FULFILLMENT"};
        var cart=new Cart{CustomerId=owner.Id,Status=CartStatus.Active};
        var address=new CustomerAddress{CustomerId=owner.Id,Title="Fixture",RecipientName="Fixture",RecipientPhone=owner.Phone,
            Province="زنجان",City="زنجان",AddressLine="Fixture only",PostalCode="1234567890"};
        var method=new DeliveryMethod{Name="Synthetic delivery",Kind=DeliveryMethodKind.FixedFee,FeeIrr=50000,IsEnabled=false,Nationwide=true,ModifiedByAdminId=adminId};
        db.AddRange(product,warehouse,cart,address,method);await db.SaveChangesAsync();
        var variant=new ProductVariant{ProductId=product.Id,Sku="SESSION-FULFILLMENT",RetailPriceIrr=100000};
        db.Add(variant);await db.SaveChangesAsync();
        var number="KH-"+Guid.NewGuid().ToString("N").ToUpperInvariant();
        var order=new Order{CustomerId=owner.Id,CartId=cart.Id,OperationId=Guid.NewGuid(),Number=number,IsRehearsal=false,Status=OrderStatus.Paid,
            SourceAddressId=address.Id,AddressTitle=address.Title,RecipientName=address.RecipientName,RecipientPhone=owner.Phone,
            Province=address.Province,City=address.City,AddressLine=address.AddressLine,PostalCode=address.PostalCode,
            RetailIrr=200000,TotalIrr=200000,CreatedUtc=now.AddMinutes(-1),ModifiedUtc=now,ExpiresUtc=now.AddMinutes(29),
            PaymentReference="ZP-LIVE|123456789",
            Items={new OrderItem{ProductVariantId=variant.Id,ProductName=product.PersianName,ProductSlug=product.Slug,Sku=variant.Sku,VariantLabel="Fixture",
                Quantity=2,RetailUnitIrr=100000,UnitIrr=100000,TotalIrr=200000}}};
        db.Add(order);db.InventoryBalances.Add(new InventoryBalance{ProductVariantId=variant.Id,WarehouseId=warehouse.Id,OnHandQuantity=8,ReservedQuantity=0});
        await db.SaveChangesAsync();
        db.OrderReservations.Add(new OrderReservation{OrderId=order.Id,ProductVariantId=variant.Id,WarehouseId=warehouse.Id,Quantity=2,
            CreatedUtc=order.CreatedUtc,CompletedUtc=now,Status=OrderReservationStatus.Consumed});
        db.OrderStatusHistory.Add(new OrderHistory{OrderId=order.Id,FromStatus=OrderStatus.Reserved,ToStatus=OrderStatus.Paid,
            Actor=OrderHistoryActor.VerifiedGateway,RecordedUtc=now});
        db.InventoryTransactions.Add(new InventoryTransaction{ProductVariantId=variant.Id,WarehouseId=warehouse.Id,QuantityDelta=-2,
            TransactionType="OrderSale",Reference="008D|"+number,CreatedUtc=now});
        await db.SaveChangesAsync();
        var authority="A"+new string('F',35);var version=Guid.NewGuid();var attempt=Guid.NewGuid();
        var addressRevision=Convert.ToBase64String(address.RowVersion);var methodRevision=Convert.ToBase64String(method.RowVersion);
        await db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT dbo.OrderDeliverySnapshots(OrderId,MethodId,AddressId,MethodTitle,Kind,MethodRevision,AddressRevision,ProvinceKey,CityKey,
                GoodsIrr,DeliveryFeeIrr,PayableIrr,QuoteIssuedUtc,QuoteExpiresUtc,CreatedUtc,ApprovalDigest)
            VALUES({order.Id},{method.Id},{address.Id},{method.Name},1,{methodRevision},{addressRevision},N'زنجان',N'زنجان',
                200000,50000,250000,{order.CreatedUtc},{order.CreatedUtc.AddMinutes(15)},{order.CreatedUtc},{new string('A',64)});
            INSERT dbo.PaymentAttempts(Id,OrderId,Mode,AmountIrr,State,Authority,Reference,CreatedUtc,UpdatedUtc,EvidenceUtc,
                MerchantVersion,ApplicationOutcome,ApplicationUtc,VerificationClaims,NextVerifyUtc)
            VALUES({attempt},{order.Id},2,250000,8,{authority},123456789,{order.CreatedUtc},{now},{now},{version},1,{now},1,{now.AddSeconds(30)});");
        return new(order.Id,number,authority);
    }

    private static void Check(bool success,string label)
    {
        if(!success)throw new InvalidOperationException("FAIL fulfillment HTTP: "+label);
        Console.WriteLine("PASS fulfillment HTTP: "+label);
    }
    private static string Field(string html,string name)
    {
        var tag=Regex.Matches(html,@"<input\b[^>]*>").Select(x=>x.Value).Single(x=>x.Contains("name=\""+name+"\"",StringComparison.Ordinal));
        var m=Regex.Match(tag,"value=\"([^\"]*)\"");
        return m.Success?WebUtility.HtmlDecode(m.Groups[1].Value):"";
    }
    private static string Token(string html)
    {
        var m=Regex.Match(html,@"name=""__RequestVerificationToken""[^>]*value=""([^""]+)""");
        if(!m.Success)throw new InvalidOperationException("Fixture CSRF field missing.");
        return WebUtility.HtmlDecode(m.Groups[1].Value);
    }
    private static async Task<string> Page(HttpClient session,string path)
    {
        using var r=await session.GetAsync(path);
        if(r.StatusCode!=HttpStatusCode.OK)throw new InvalidOperationException("Expected successful fixture page: "+path+" status "+r.StatusCode);
        return WebUtility.HtmlDecode(await r.Content.ReadAsStringAsync());
    }

    internal static async Task RunAsync(KhatoonDbContext db,Fixture fixture,HttpClient admin,HttpClient owner,HttpClient other,HttpClient guest)
    {
        var adminUrl="/admin/orders/"+fixture.OrderId;
        var receiptUrl="/cart/order/"+fixture.Number;
        using(var response=await other.GetAsync(receiptUrl))Check(response.StatusCode==HttpStatusCode.NotFound,"foreign owner receipt hidden");
        using(var response=await guest.GetAsync(receiptUrl))Check((int)response.StatusCode is >=300 and <400,"anonymous receipt requires login");
        using(var response=await owner.GetAsync(adminUrl))Check((int)response.StatusCode is >=300 and <400,"customer cannot access admin shipment page");
        var first=await Page(admin,adminUrl);
        Check(first.Contains("data-fulfillment-form")&&first.Contains("ثبت شروع آماده‌سازی")&&!first.Contains(fixture.Authority),"actual administrator sees only eligible first action; no authority");
        var customer=await Page(owner,receiptUrl);
        Check(customer.Contains("data-customer-fulfillment")&&!customer.Contains("data-fulfillment-form")&&!customer.Contains(fixture.Authority),"actual owner no fake tracking or admin controls");
        Dictionary<string,string> Fields(string html,string state)
            =>new(){{"operation",Field(html,"operation")},{"revision",Field(html,"revision")},{"state",state},{"confirmed","true"},{"__RequestVerificationToken",Token(html)}};
        async Task<HttpStatusCode> Post(HttpClient session,Dictionary<string,string> fields)
        {using var r=await session.PostAsync(adminUrl+"?handler=Fulfillment",new FormUrlEncodedContent(fields));return r.StatusCode;}
        var pack=Fields(first,"Packing");
        var noCsrf=new Dictionary<string,string>(pack);noCsrf.Remove("__RequestVerificationToken");
        Check(await Post(admin,noCsrf)==HttpStatusCode.BadRequest,"actual admin POST requires CSRF");
        Check((int)await Post(owner,pack) is >=300 and <500,"customer mutation rejected");
        Check(await Post(admin,pack)==HttpStatusCode.Redirect&&await Post(admin,pack)==HttpStatusCode.Redirect,"actual confirmed admin packing and idempotent retry");
        db.ChangeTracker.Clear();
        Check(await db.OrderFulfillmentEvents.CountAsync()==1,"only one packing event persisted");
        var next=await Page(admin,adminUrl);var dispatch=Fields(next,"Dispatched");
        dispatch["carrier"]="شرکت حمل آزمایشی";dispatch["tracking"]="TRACK-1234";
        var stale=new Dictionary<string,string>(dispatch);stale["revision"]="";stale["operation"]=Guid.NewGuid().ToString();
        Check(await Post(admin,stale)==HttpStatusCode.Redirect&&await db.OrderFulfillmentEvents.CountAsync()==1,"actual stale revision rejected");
        Check(await Post(admin,dispatch)==HttpStatusCode.Redirect&&await db.OrderFulfillmentEvents.CountAsync()==2,"actual dispatch records supplied carrier/tracking");
        customer=await Page(owner,receiptUrl);
        Check(customer.Contains("TRACK-1234")&&customer.Contains("شرکت حمل آزمایشی")&&!customer.Contains(dispatch["operation"])&&!customer.Contains(fixture.Authority),
            "owner sees actual recorded tracking; no internal operation or payment authority");
        var third=await Page(admin,adminUrl);var delivered=Fields(third,"Delivered");
        Check(await Post(admin,delivered)==HttpStatusCode.Redirect&&await db.OrderFulfillmentEvents.CountAsync()==3,"actual confirmed delivery recorded");
        var final=await Page(admin,adminUrl);
        Check(!final.Contains("data-fulfillment-form")&&(await Page(owner,receiptUrl)).Contains("تحویل شده"),"terminal actual UI read-only");
        db.ChangeTracker.Clear();
        var order=await db.Orders.SingleAsync(x=>x.Id==fixture.OrderId);
        Check(order.Status==OrderStatus.Paid&&order.PaymentReference=="ZP-LIVE|123456789"&&
            (await db.InventoryBalances.SingleAsync()).OnHandQuantity==8&&(await db.InventoryBalances.SingleAsync()).ReservedQuantity==0&&
            await db.InventoryTransactions.CountAsync()==1&&await db.PaymentAttempts.CountAsync()==1,
            "actual fulfillment never modifies payment, physical stock, or monetary history");
    }
}
