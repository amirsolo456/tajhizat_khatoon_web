using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using System.Net;
using System.Text;
using System.Text.Json;
using Store.Data;
using Store.Services.Payments;

static void Check(bool value,string label)
{
    if (!value) throw new Exception("FAIL: "+label);
    Console.WriteLine("PASS: "+label);
}
static async Task Reject<T>(Func<Task> action,string label) where T:Exception
{
    try { await action(); } catch(T) { Check(true,label); return; }
    throw new Exception("FAIL: "+label);
}

if (!OperatingSystem.IsWindows()) throw new InvalidOperationException("Run disposable SQL checks on Windows LocalDB only.");
// No external database configuration accepted; new GUID database only.
var dbName="KhatoonPaymentChecks_"+Guid.NewGuid().ToString("N");
var options=new DbContextOptionsBuilder<KhatoonDbContext>()
    .UseSqlServer($"Server=(localdb)\\MSSQLLocalDB;Database={dbName};Integrated Security=True;TrustServerCertificate=True").Options;
KhatoonDbContext Open()=>new(options);
var now=DateTime.UtcNow;
await using var setup=Open();
try
{
    Check(!setup.Database.HasPendingModelChanges(),"snapshot agrees with runtime");
    // Populate predecessor schema first: the new table must be additive.
    var migrator=setup.GetService<IMigrator>();
    var migrations=setup.Database.GetMigrations().ToArray();
    Check(migrations.TakeLast(13).SequenceEqual(new[]{"20270101020000_AddProductReviews","20270101030000_AddPaymentAttempts","20270101040000_AddPaymentApplicationEvidence","20270101050000_AddDeliveryMethods","20270101060000_AddOrderDeliverySnapshots","20270101070000_AddLivePaymentReviewEvidence","20270101100000_AddPublicInformationPages","20270101110000_AddPaymentInquiryEvidence","20270101120000_AddOrderFulfillmentEvents","20270101130000_AddZibalPaymentMode","20270101140000_AddPaymentReceiptIntegrity","20270101150000_AddMinimumOrderQuantity","20270101160000_AddStockPurchaseReceipts"}),"exact review, payment, delivery and stock purchase migration chain");
    await migrator.MigrateAsync("20270101020000_AddProductReviews");
    Check((await setup.Database.GetPendingMigrationsAsync()).SequenceEqual(new[]{"20270101030000_AddPaymentAttempts","20270101040000_AddPaymentApplicationEvidence","20270101050000_AddDeliveryMethods","20270101060000_AddOrderDeliverySnapshots","20270101070000_AddLivePaymentReviewEvidence","20270101100000_AddPublicInformationPages","20270101110000_AddPaymentInquiryEvidence","20270101120000_AddOrderFulfillmentEvents","20270101130000_AddZibalPaymentMode","20270101140000_AddPaymentReceiptIntegrity","20270101150000_AddMinimumOrderQuantity","20270101160000_AddStockPurchaseReceipts"}),"predecessor schema has only intended additive migrations pending");
    var customer=new Customer {Phone="+989120000001",Name="Private Fixture",DisplayName="Public Fixture",DisplayNameConsentUtc=now,DisplayNameDecisionUtc=now};
    var product=new Product {PersianName="fixture",Slug="payment-upgrade-review",IsPublished=true};
    await setup.Database.ExecuteSqlInterpolatedAsync($"INSERT dbo.Products(PersianName,Slug,IsPublished,IsActive,IsArchived,CreatedUtc,ModifiedUtc) VALUES({product.PersianName},{product.Slug},1,1,0,SYSUTCDATETIME(),SYSUTCDATETIME())");
    product.Id=await setup.Database.SqlQuery<long>($"SELECT Id AS [Value] FROM dbo.Products WHERE Slug={product.Slug}").SingleAsync();
    setup.Customers.Add(customer);
    await setup.SaveChangesAsync();
    var review=new ProductReview {ProductId=product.Id,CustomerId=customer.Id,Rating=5,Text="Synthetic CI fixture only",Status=ReviewStatus.Pending,PublicConsent=true,CreatedUtc=now,SubmittedUtc=now,ModifiedUtc=now};
    setup.ProductReviews.Add(review);
    var cart=new Cart { CustomerId=customer.Id, Status=CartStatus.Active };
    setup.Carts.Add(cart);
    await setup.SaveChangesAsync();
    Order Fixture()=>new()
    {
        CustomerId=customer.Id,CartId=cart.Id,OperationId=Guid.NewGuid(),Number="KH-"+Guid.NewGuid().ToString("N").ToUpperInvariant(),
        Status=OrderStatus.Reserved,IsRehearsal=true,SourceAddressId=1,AddressTitle="fixture",
        RecipientName="fixture",RecipientPhone=customer.Phone,Province="fixture",City="fixture",AddressLine="fixture",
        PostalCode="1234567890",RetailIrr=100000,TotalIrr=100000,CreatedUtc=now,ModifiedUtc=now,ExpiresUtc=now.AddMinutes(30)
    };
    var orders=Enumerable.Range(0,6).Select(_=>Fixture()).ToArray();
    setup.Orders.AddRange(orders);
    await setup.SaveChangesAsync();
    var oldHistory=(await setup.Database.GetAppliedMigrationsAsync()).ToArray();
    Check(oldHistory.Length==13&&oldHistory.Last()=="20270101020000_AddProductReviews","exact review-stage predecessor");
    var reviewVersion=review.RowVersion.ToArray();
    await setup.Database.MigrateAsync();
    Check(!(await setup.Database.GetPendingMigrationsAsync()).Any(),"additive migration completes on populated predecessor DB");
    Check(!await setup.StockPurchaseReceipts.AnyAsync()&&!await setup.StockPurchaseReceiptLines.AnyAsync(),"purchase receipts start empty; no fictional inventory history");
    Check(!await setup.DeliveryMethods.AnyAsync()&&!await setup.DeliveryCoverages.AnyAsync(),"delivery settings start empty, no fictional rates");
    Check(!await setup.PublicInformationPages.AnyAsync(),"public information starts empty; no publication claims seeded");
    Check(!await setup.PaymentReviewEvents.AnyAsync(),"payment review audit starts empty");
    Check(!await setup.PaymentInquiryEvidence.AnyAsync()&&!await setup.PaymentReviewResolutions.AnyAsync()&&!await setup.OrderFulfillmentEvents.AnyAsync(),"inquiry and resolution evidence start empty");
    Check((await setup.Database.GetAppliedMigrationsAsync()).Take(oldHistory.Length).SequenceEqual(oldHistory),"existing migration history preserved");
    Check(await setup.Orders.CountAsync()==orders.Length && await setup.Customers.CountAsync()==1 &&
        await setup.Carts.CountAsync()==1 && await setup.PaymentAttempts.CountAsync()==0,"existing business rows preserved and attempts initially empty");
    setup.ChangeTracker.Clear();
    Check((await setup.Products.AsNoTracking().SingleAsync()).MinimumOrderQuantity==1,"legacy product gets default minimum one");
    var existingCustomer=await setup.Customers.AsNoTracking().SingleAsync();
    var existingReview=await setup.ProductReviews.AsNoTracking().SingleAsync();
    Check(existingCustomer.Name=="Private Fixture"&&existingCustomer.DisplayName=="Public Fixture"&&existingCustomer.DisplayNameConsentUtc==now&&existingCustomer.DisplayNameDecisionUtc==now,"preexisting customer identity and consent preserved");
    Check(existingReview.Id==review.Id&&existingReview.Text=="Synthetic CI fixture only"&&existingReview.Status==ReviewStatus.Pending&&existingReview.PublicConsent&&existingReview.RowVersion.SequenceEqual(reviewVersion),"preexisting genuine-review schema and synthetic fixture unchanged");
    await setup.Database.ExecuteSqlRawAsync("DBCC CHECKDB WITH NO_INFOMSGS");
    var ids=orders.Select(_=>Guid.NewGuid()).ToArray();
    await Reject<InvalidOperationException>(()=>Task.FromResult(PaymentAttempt.Create(orders[0],customer.Id+1,Guid.NewGuid(),ZarinpalMode.Sandbox,now)), "ownership mismatch rejected");
    await Reject<InvalidOperationException>(()=>Task.FromResult(PaymentAttempt.Create(orders[0],customer.Id,Guid.NewGuid(),ZarinpalMode.Live,now)), "rehearsal cannot use live mode");
    await Reject<InvalidOperationException>(()=>Task.FromResult(PaymentAttempt.Create(orders[0],customer.Id,Guid.NewGuid(),ZarinpalMode.Sandbox,now.AddHours(1))), "expired order rejected at creation");
    foreach(var (order,id) in orders.Zip(ids))
        setup.PaymentAttempts.Add(PaymentAttempt.Create(order,customer.Id,id,ZarinpalMode.Sandbox,now));
    await setup.SaveChangesAsync();
    await using(var duplicate=Open())
    {
        duplicate.PaymentAttempts.Add(PaymentAttempt.Create(orders[0],customer.Id,Guid.NewGuid(),ZarinpalMode.Sandbox,now));
        await Reject<DbUpdateException>(()=>duplicate.SaveChangesAsync(),"duplicate attempt for order rejected");
    }
    await using var a=Open();
    await using var b=Open();
    var first=await a.PaymentAttempts.SingleAsync(x=>x.Id==ids[0]);
    var second=await b.PaymentAttempts.SingleAsync(x=>x.Id==ids[0]);
    var lease=first.BeginRequest(now.AddSeconds(1));
    second.BeginRequest(now.AddSeconds(1));
    await a.SaveChangesAsync();
    await Reject<DbUpdateConcurrencyException>(()=>b.SaveChangesAsync(),"concurrent request lease fenced by rowversion");
    string Authority(char ch)=>"S"+new string(ch,35);
    ZarinpalRequestResult Ready(char ch)=>new(ZarinpalRequestState.ReadyToRedirect,100,Authority(ch));
    ZarinpalVerifyResult Receipt(long reference)=>new(ZarinpalVerifyState.Verified,100,reference,100000);
    Check(!first.CompleteRequest(Guid.NewGuid(),Ready('a'),now.AddSeconds(2)),"foreign lease rejected");
    // The only HTTP transport here is a fully in-memory scripted handler.
    using var gateway=new ZarinpalGateway(
        ZarinpalGatewaySettings.Parse("Sandbox","12345678-1234-4321-8765-123456789abc","https://localhost:5001",true,false),
        new FakeHandler(async (message,ct)=>
        {
            using var body=JsonDocument.Parse(await message.Content!.ReadAsStringAsync(ct));
            Check(body.RootElement.GetProperty("amount").GetInt64()==first.AmountIrr,"adapter sends persisted exact IRR");
            if (message.RequestUri!.AbsolutePath.EndsWith("/request.json",StringComparison.Ordinal))
            {
                Check(body.RootElement.GetProperty("currency").GetString()=="IRR","request specifies IRR");
                return JsonSerializer.Serialize(new {data=new { code=100, authority=Authority('a')},errors=Array.Empty<object>()});
            }
            Check(message.RequestUri.AbsolutePath.EndsWith("/verify.json",StringComparison.Ordinal),"only expected verify endpoint");
            Check(body.RootElement.GetProperty("authority").GetString()==Authority('a'),"verify uses persisted authority");
            return """{"data":{"code":100,"ref_id":1},"errors":[]}""";
        }),TimeSpan.FromSeconds(5));
    var requested=await gateway.RequestAsync(first.AmountIrr,orders[0].Number);
    Check(first.CompleteRequest(lease,requested,now.AddSeconds(2)),"authority persisted from fake transport");
    await a.SaveChangesAsync();
    var verify=first.BeginVerify(now.AddSeconds(3));
    await a.SaveChangesAsync();
    Check(!first.CompleteVerify(verify,Authority('z'),Receipt(1),now.AddSeconds(4)),"mismatched authority refused");
    Check(first.CompleteVerify(verify,Authority('a'),new(ZarinpalVerifyState.Verified,100,1,1),now.AddSeconds(4)) &&
        first.State==PaymentAttemptState.VerifyUnknown,"mismatched amount not accepted");
    await a.SaveChangesAsync();
    verify=first.BeginVerify(now.AddSeconds(5));
    await a.SaveChangesAsync();
    var verified=await gateway.VerifyAsync(first.AmountIrr,first.Authority);
    Check(first.CompleteVerify(verify,Authority('a'),verified,now.AddSeconds(6)) &&
        first.State==PaymentAttemptState.ReceiptVerified,"exact receipt stored without changing order");
    await a.SaveChangesAsync();
    Check(!first.CompleteVerify(verify,Authority('a'),Receipt(1),now.AddSeconds(7)),"receipt replay ignored");
    await using(var read=Open())
    {
        Check((await read.Orders.SingleAsync(x=>x.Id==orders[0].Id)).Status==OrderStatus.Reserved,"order lifecycle unchanged");
        Check((await read.PaymentAttempts.SingleAsync(x=>x.Id==ids[0])).Reference==1,"receipt durable");
    }
    var unknown=await a.PaymentAttempts.SingleAsync(x=>x.Id==ids[1]);
    var unknownLease=unknown.BeginRequest(now.AddSeconds(1));
    await a.SaveChangesAsync();
    Check(!unknown.CompleteRequest(unknownLease,Ready('b'),now.AddMinutes(3)),"late request result fenced");
    Check(unknown.RecoverExpiredLease(now.AddMinutes(3)) && unknown.State==PaymentAttemptState.RequestUnknown,"request timeout quarantined");
    await a.SaveChangesAsync();
    await Reject<InvalidOperationException>(()=>Task.FromResult(unknown.BeginRequest(now.AddMinutes(4))),"request unknown cannot be retried");
    var older=await a.PaymentAttempts.SingleAsync(x=>x.Id==ids[2]);
    var token=older.BeginRequest(now.AddSeconds(1));
    older.CompleteRequest(token,Ready('c'),now.AddSeconds(2));
    await a.SaveChangesAsync();
    var v=older.BeginVerify(now.AddSeconds(3));
    await a.SaveChangesAsync();
    Check(older.RecoverExpiredLease(now.AddMinutes(3)),"verify expired lease recoverable");
    await a.SaveChangesAsync();
    var retry=older.BeginVerify(now.AddMinutes(4));
    await a.SaveChangesAsync();
    Check(!older.CompleteVerify(v,Authority('c'),Receipt(2),now.AddMinutes(4)),"stale verify writer fenced");
    Check(older.CompleteVerify(retry,Authority('c'),new(ZarinpalVerifyState.AlreadyVerified,101,2),now.AddMinutes(4)) &&
        older.State==PaymentAttemptState.ReconciliationRequired,"101 requires reconciliation");
    await a.SaveChangesAsync();
    // Save the lease inside a transaction, then rollback before any I/O.
    await using(var rolled=Open())
    {
        await using var tx=await rolled.Database.BeginTransactionAsync();
        var p=await rolled.PaymentAttempts.SingleAsync(x=>x.Id==ids[3]);
        p.BeginRequest(now.AddSeconds(1));
        await rolled.SaveChangesAsync();
        await tx.RollbackAsync();
    }
    await using(var afterRollback=Open())
    {
        var p=await afterRollback.PaymentAttempts.SingleAsync(x=>x.Id==ids[3]);
        Check(p.State==PaymentAttemptState.Created && p.LeaseToken is null,"rolled-back lease never becomes durable");
        Check(await afterRollback.PaymentAttempts.CountAsync()==ids.Length &&
            await afterRollback.Orders.CountAsync()==orders.Length,"rollback and rejected duplicates preserve row counts");
    }
    await using(var duplicateAuthority=Open())
    {
        var p=await duplicateAuthority.PaymentAttempts.SingleAsync(x=>x.Id==ids[3]);
        var t=p.BeginRequest(now.AddSeconds(1)); p.CompleteRequest(t,Ready('a'),now.AddSeconds(2));
        await Reject<DbUpdateException>(()=>duplicateAuthority.SaveChangesAsync(),"cross-order duplicate authority rejected by SQL");
    }
    await using(var duplicateReceipt=Open())
    {
        var p=await duplicateReceipt.PaymentAttempts.SingleAsync(x=>x.Id==ids[4]);
        var t=p.BeginRequest(now.AddSeconds(1)); p.CompleteRequest(t,Ready('d'),now.AddSeconds(2));
        await duplicateReceipt.SaveChangesAsync();
        t=p.BeginVerify(now.AddSeconds(3)); p.CompleteVerify(t,Authority('d'),Receipt(1),now.AddSeconds(4));
        await Reject<DbUpdateException>(()=>duplicateReceipt.SaveChangesAsync(),"cross-order duplicate receipt rejected by SQL");
    }
    var noRef=await a.PaymentAttempts.SingleAsync(x=>x.Id==ids[5]);
    var noRefToken=noRef.BeginRequest(now.AddSeconds(1));
    noRef.CompleteRequest(noRefToken,Ready('e'),now.AddSeconds(2));
    await a.SaveChangesAsync();
    noRefToken=noRef.BeginVerify(now.AddSeconds(3));
    await a.SaveChangesAsync();
    using var alreadyVerified=new ZarinpalGateway(
        ZarinpalGatewaySettings.Parse("Sandbox","12345678-1234-4321-8765-123456789abc","https://localhost:5001",true,false),
        new FakeHandler((_,_)=>Task.FromResult("""{"data":{"code":101},"errors":[]}""")),TimeSpan.FromSeconds(5));
    var noRefReply=await alreadyVerified.VerifyAsync(noRef.AmountIrr,noRef.Authority);
    Check(noRef.CompleteVerify(noRefToken,Authority('e'),noRefReply,now.AddSeconds(4)) &&
        noRef.State==PaymentAttemptState.ReconciliationRequired && noRef.Reference is null,"adapter 101 without reference must still reconcile");
    await a.SaveChangesAsync();
    await Reject<InvalidOperationException>(()=>Task.FromResult(noRef.BeginVerify(now.AddSeconds(5))),"101 reconciliation cannot automatically verify again");
    await using(var raw=Open())
    {
        await Reject<Microsoft.Data.SqlClient.SqlException>(()=>raw.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.PaymentAttempts SET AmountIrr=0 WHERE Id={ids[0]}"),"SQL amount check rejects invalid values");
        await Reject<Microsoft.Data.SqlClient.SqlException>(()=>raw.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.PaymentAttempts SET Reference=NULL WHERE Id={ids[0]}"),"SQL receipt check rejects missing evidence");
    }
    Console.WriteLine("All 011-B1 disposable database checks passed; no order paid, no gateway called.");
}
finally { await setup.Database.EnsureDeletedAsync(); }

await B2Checks.RunAsync();
await B3b1Checks.RunAsync();
await B3b2Checks.RunAsync();

sealed class FakeHandler(Func<HttpRequestMessage,CancellationToken,Task<string>> respond):HttpMessageHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken)
        =>new(HttpStatusCode.OK) {Content=new StringContent(await respond(request,cancellationToken),Encoding.UTF8,"application/json")};
}
