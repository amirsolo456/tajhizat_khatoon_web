using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Store.Data;
using Store.Services;
using Store.Services.Payments;

internal static class B3b2Checks
{
    private static void Check(bool truth,string label)
    {if(!truth)throw new Exception("FAIL B3b2: "+label);Console.WriteLine("PASS B3b2: "+label);}
    private sealed class Env:IWebHostEnvironment
    {
        public string EnvironmentName {get;set;}=Environments.Development;
        public string ApplicationName {get;set;}="Store.PaymentAttempt.Checks";
        public string WebRootPath {get;set;}="";
        public IFileProvider WebRootFileProvider {get;set;}=new NullFileProvider();
        public string ContentRootPath {get;set;}="";
        public IFileProvider ContentRootFileProvider {get;set;}=new NullFileProvider();
    }
    private sealed class FixtureAuth:IAuthenticationService
    {
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context,string? scheme)
        {
            if(scheme!=CustomerPhoneAuth.Scheme||!long.TryParse(context.Request.Headers["X-Fixture-Owner"],out var id)||id<=0)
                return Task.FromResult(AuthenticateResult.NoResult());
            var principal=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(CustomerPhoneAuth.CustomerClaim,id.ToString()),new Claim(ClaimTypes.NameIdentifier,id.ToString())},scheme));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal,scheme)));
        }
        public Task ChallengeAsync(HttpContext c,string? s,AuthenticationProperties? p)=>throw new NotSupportedException();
        public Task ForbidAsync(HttpContext c,string? s,AuthenticationProperties? p)=>throw new NotSupportedException();
        public Task SignInAsync(HttpContext c,string? s,ClaimsPrincipal u,AuthenticationProperties? p)=>throw new NotSupportedException();
        public Task SignOutAsync(HttpContext c,string? s,AuthenticationProperties? p)=>throw new NotSupportedException();
    }
    private sealed class ManualTime(DateTimeOffset now):TimeProvider
    {
        private DateTimeOffset value=now;
        public override DateTimeOffset GetUtcNow()=>value;
        public void Advance(TimeSpan span)=>value=value.Add(span);
    }
    internal static async Task RunAsync()
    {
        var name="KhatoonPayableChecks_"+Guid.NewGuid().ToString("N");
        var options=new DbContextOptionsBuilder<KhatoonDbContext>()
            .UseSqlServer($"Server=(localdb)\\MSSQLLocalDB;Database={name};Integrated Security=True;TrustServerCertificate=True").Options;
        KhatoonDbContext Open()=>new(options);
        await using var db=Open();
        if(await db.Database.CanConnectAsync())throw new InvalidOperationException("Disposable database already exists.");
        var ct=CancellationToken.None;
        try
        {
            await db.GetService<IMigrator>().MigrateAsync("20270101060000_AddOrderDeliverySnapshots");
            Check((await db.Database.GetAppliedMigrationsAsync()).Count()==17,"exact payable predecessor");
            var time=new ManualTime(DateTimeOffset.UtcNow);var now=time.GetUtcNow().UtcDateTime;
            var user=new Customer{Phone="+989120000071"};
            var other=new Customer{Phone="+989120000072"};
            var product=new Product{PersianName="Fixture",Slug="b3b2-fixture",IsPublished=true};
            var warehouse=new Warehouse{Name="Fixture",Code="B3B2"};
            var admin=new AdminUser{UserName="B3B2-fixture"};
            var nonAdmin=new AdminUser{UserName="B3B2-not-admin"};
            var role=new AdminRole{Name="Administrator",NormalizedName="ADMINISTRATOR"};
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT dbo.Products(PersianName,Slug,IsPublished,IsActive,IsArchived,CreatedUtc,ModifiedUtc) VALUES({product.PersianName},{product.Slug},1,1,0,SYSUTCDATETIME(),SYSUTCDATETIME())");
            product.Id=await db.Database.SqlQuery<long>($"SELECT Id AS [Value] FROM dbo.Products WHERE Slug={product.Slug}").SingleAsync();
            db.AddRange(user,other,warehouse,admin,nonAdmin,role);await db.SaveChangesAsync();
            db.UserRoles.Add(new IdentityUserRole<long>{UserId=admin.Id,RoleId=role.Id});
            var variant=new ProductVariant{ProductId=product.Id,Sku="B3B2",RetailPriceIrr=100000};
            var cart=new Cart{CustomerId=user.Id,Status=CartStatus.Active};
            var address=new CustomerAddress{CustomerId=user.Id,Title="fixture",RecipientName="fixture",RecipientPhone=user.Phone,
                Province="زنجان",City="زنجان",AddressLine="fixture",PostalCode="1234567890"};
            var method=new DeliveryMethod{Name="Fixture fixed",Kind=DeliveryMethodKind.FixedFee,FeeIrr=50000,IsEnabled=true,Nationwide=true,ModifiedByAdminId=admin.Id};
            db.AddRange(variant,cart,address,method);await db.SaveChangesAsync();
            // The payable predecessor is populated before adding the review/retry
            // schema. These are non-public synthetic orders in a disposable DB.
            Order Make()=>new(){CustomerId=user.Id,CartId=cart.Id,OperationId=Guid.NewGuid(),Number="KH-"+Guid.NewGuid().ToString("N").ToUpperInvariant(),
                IsRehearsal=false,Status=OrderStatus.Reserved,SourceAddressId=address.Id,AddressTitle=address.Title,
                RecipientName=address.RecipientName,RecipientPhone=address.RecipientPhone,Province=address.Province,City=address.City,
                AddressLine=address.AddressLine,PostalCode=address.PostalCode,RetailIrr=200000,TotalIrr=200000,
                CreatedUtc=now,ModifiedUtc=now,ExpiresUtc=now.AddMinutes(30),
                Items={new OrderItem{ProductVariantId=variant.Id,ProductName="Fixture",ProductSlug=product.Slug,Sku=variant.Sku,VariantLabel="fixture",
                    Quantity=2,RetailUnitIrr=100000,UnitIrr=100000,TotalIrr=200000}}};
            var orders=Enumerable.Range(0,12).Select(_=>Make()).ToArray();db.Orders.AddRange(orders);await db.SaveChangesAsync();
            foreach(var o in orders)
            {
                var approval=new DeliveryCheckoutApproval(user.Id,o.OperationId,30,new string('A',64),address.Id,Convert.ToBase64String(address.RowVersion),
                    method.Id,Convert.ToBase64String(method.RowVersion),method.Name,method.Kind,"زنجان","زنجان",null,
                    200000,50000,250000,now,now.AddMinutes(15));
                db.OrderDeliverySnapshots.Add(OrderDeliverySnapshot.Create(o,approval,now));
                db.OrderReservations.Add(new OrderReservation{OrderId=o.Id,ProductVariantId=variant.Id,WarehouseId=warehouse.Id,Quantity=2,Status=OrderReservationStatus.Held,CreatedUtc=now});
            }
            db.InventoryBalances.Add(new InventoryBalance{ProductVariantId=variant.Id,WarehouseId=warehouse.Id,OnHandQuantity=40,ReservedQuantity=24});
            await db.SaveChangesAsync();
            await db.Database.MigrateAsync();
            db.ChangeTracker.Clear();
            Check(!db.Database.HasPendingModelChanges()&&(await db.Database.GetAppliedMigrationsAsync()).Count()==24&&
                await db.OrderDeliverySnapshots.CountAsync()==12&&await db.PaymentReviewEvents.CountAsync()==0&&await db.PublicInformationPages.CountAsync()==0&&await db.PaymentInquiryEvidence.CountAsync()==0&&await db.PaymentReviewResolutions.CountAsync()==0&&await db.OrderFulfillmentEvents.CountAsync()==0,"additive review schema preserves all frozen payable rows");
            var v1=Guid.NewGuid();var v2=Guid.NewGuid();int requests=0,verifies=0,newCalls=0,timeoutCalls=0,inquiryCalls=0;
            var inquiryEntered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var inquiryRelease=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            bool contradictory=false;
            var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            string Authority(int i)=>"A"+new string((char)('a'+i),35);
            int Index(string number)=>Array.FindIndex(orders,o=>o.Number==number);
            int AuthorityIndex(string? value)=>value is null?-1:value[1]-'a';
            async Task<ZarinpalRequestResult> Request(long amount,string number,CancellationToken cancel)
            {
                Interlocked.Increment(ref requests);var index=Index(number);
                await using var seen=Open();
                var p=await seen.PaymentAttempts.SingleAsync(x=>x.OrderId==orders[index].Id,cancel);
                Check(p.State==PaymentAttemptState.Requesting&&p.LeaseToken is not null&&p.AmountIrr==250000&&amount==250000&&p.MerchantVersion==v1,
                    "live-shaped request lease and frozen payable committed before fake I/O");
                if(index==4)throw new HttpRequestException("synthetic request timeout");
                return new(ZarinpalRequestState.ReadyToRedirect,100,Authority(index),new Uri("https://example.invalid/untrusted"));
            }
            async Task<ZarinpalVerifyResult> Verify(long amount,string? authority,CancellationToken cancel)
            {
                Interlocked.Increment(ref verifies);var index=AuthorityIndex(authority);
                await using var seen=Open();
                var p=await seen.PaymentAttempts.SingleAsync(x=>x.OrderId==orders[index].Id,cancel);
                Check(p.State==PaymentAttemptState.Verifying&&p.LeaseToken is not null&&p.AmountIrr==250000&&amount==250000&&p.MerchantVersion==v1,
                    "live-shaped verify lease exact persisted authority and payable before fake I/O");
                if(index==10){entered.TrySetResult();await release.Task.WaitAsync(cancel);}
                if(index==5){Interlocked.Increment(ref timeoutCalls);throw new HttpRequestException("synthetic verify timeout");}
                return index switch
                {
                    1=>new(ZarinpalVerifyState.AlreadyVerified,101),
                    2=>new(ZarinpalVerifyState.Verified,100,992,200000),
                    3=>new(ZarinpalVerifyState.Verified,100,990,amount),
                    _=>new(ZarinpalVerifyState.Verified,100,990+index,amount)
                };
            }
            async Task<ZarinpalInquiryResult> Inquiry(string? authority,CancellationToken cancel)
            {
                Interlocked.Increment(ref inquiryCalls);var index=AuthorityIndex(authority);
                await using var seen=Open();
                var p=await seen.PaymentAttempts.SingleAsync(x=>x.OrderId==orders[index].Id,cancel);
                var pending=await seen.PaymentInquiryEvidence.SingleAsync(x=>x.PaymentAttemptId==p.Id&&x.State==PaymentInquiryState.Pending,cancel);
                Check(pending.MerchantVersion==v1&&p.Authority==authority,"inquiry exact historical version and authority claimed before I/O");
                if(index==5){inquiryEntered.TrySetResult();await inquiryRelease.Task.WaitAsync(cancel);}
                return new(index switch{1=>ZarinpalInquiryStatus.Verified,3=>ZarinpalInquiryStatus.Failed,
                    6 when contradictory=>ZarinpalInquiryStatus.Paid,_=>ZarinpalInquiryStatus.Reversed},100);
            }
            var old=new OfflinePaymentTransport(v1,Request,Verify,Inquiry);
            var current=new OfflinePaymentTransport(v2,(_,_,_)=>{newCalls++;return Task.FromResult(new ZarinpalRequestResult(ZarinpalRequestState.Indeterminate));},
                (_,_,_)=>{newCalls++;return Task.FromResult(new ZarinpalVerifyResult(ZarinpalVerifyState.Indeterminate));});
            using(var disabledRuntime=PaymentRuntime.Read(new ConfigurationBuilder().Build(),new Env{EnvironmentName=Environments.Production}))
                Check(!disabledRuntime.Initiation&&!disabledRuntime.Reconciliation&&!disabledRuntime.Configured,"normal application runtime disabled with no merchant transport");
            var runtimeVersion=MerchantVersionIdentity.Derive("12345678-1234-4321-8765-123456789abc");
            var testConfig=new Dictionary<string,string?>
            {
                ["Payments:PublicCheckoutApproved"]="true",["Payments:EnableNewCheckout"]="true",["Payments:EnableReconciliation"]="true",
                ["Payments:ActivationConfirmed"]="true",["Payments:CallbackLoggingReviewed"]="true",
                ["Payments:Integrity:ApprovedPricingDigest"]=new string('A',64),
                ["Payments:Integrity:SigningKey"]=Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)),
                ["ConnectionStrings:KhatoonEquipmentDb"]="Server=fixture-invalid;Database=KhatoonEquipmentDb;Integrated Security=True",
                ["Payments:Zarinpal:Mode"]="Live",["Payments:Zarinpal:CallbackOrigin"]="https://ariadamkhatoon.com",
                ["Payments:Zarinpal:CurrentVersion"]=runtimeVersion.ToString("D"),
                ["Payments:Zarinpal:Merchants:"+runtimeVersion.ToString("D")+":MerchantId"]="12345678-1234-4321-8765-123456789abc"
            };
            IConfiguration RuntimeConfig()=>new ConfigurationBuilder().AddInMemoryCollection(testConfig).Build();
            bool BadConfig(Env env)
            {
                try{using var invalid=PaymentRuntime.Read(RuntimeConfig(),env);return false;}catch(InvalidOperationException){return true;}
            }
            Check(BadConfig(new Env()),"production provider cannot enable in development");
            var prod=new Env{EnvironmentName=Environments.Production};
            testConfig["Payments:Integrity:ApprovedPricingDigest"]=null;Check(BadConfig(prod),"live initiation rejects missing independent price approval");
            testConfig["Payments:Integrity:ApprovedPricingDigest"]=new string('A',64);
            testConfig["Payments:EnableReconciliation"]="false";Check(BadConfig(prod),"new initiation requires recovery enabled");
            testConfig["Payments:EnableReconciliation"]="true";testConfig["Payments:CallbackLoggingReviewed"]="false";Check(BadConfig(prod),"operator logging preflight required");
            testConfig["Payments:CallbackLoggingReviewed"]="true";testConfig["Payments:Zarinpal:CallbackOrigin"]="https://example.invalid";Check(BadConfig(prod),"canonical origin required");
            testConfig["Payments:Zarinpal:CallbackOrigin"]="https://ariadamkhatoon.com";testConfig["Payments:Zarinpal:CurrentVersion"]=Guid.NewGuid().ToString();
            Check(BadConfig(prod),"unknown current merchant version rejected");
            testConfig["Payments:Zarinpal:CurrentVersion"]=runtimeVersion.ToString("D");
            testConfig["Payments:Zarinpal:Merchants:"+runtimeVersion.ToString("D")+":MerchantId"]="22345678-1234-4321-8765-123456789abc";
            Check(BadConfig(prod),"merchant identity cannot be replaced under an existing version");
            testConfig["Payments:Zarinpal:Merchants:"+runtimeVersion.ToString("D")+":MerchantId"]="12345678-1234-4321-8765-123456789abc";
            // Construct a transport but never invoke it; fixture host is deliberately
            // invalid and real API traffic is forbidden by this test harness.
            using(var active=PaymentRuntime.Read(RuntimeConfig(),prod))
            {
                Check(active.Initiation&&active.Reconciliation&&active.Configured&&
                    ((ILivePaymentAccess)active).Find(runtimeVersion) is not null&&!((ILivePaymentAccess)active).Allows(db),
                    "validated configuration binds exact version but production runtime refuses disposable LocalDB");
            }
            var registry=new OfflineMerchantRegistry(v1,new[]{old});
            var evidenceService=new PaymentReconciliationEvidenceService(Open,new FixturePaymentAccess(registry,new(false,true),new Env()),time);
            var coord=new DormantLivePaymentCoordinator(Open,registry,new(true,true),new Env(),time);
            var off=new DormantLivePaymentCoordinator(Open,registry,new(),new Env(),time);
            Check((await off.StartAsync(user.Id,orders[0].Number)).Outcome==CoordinatorOutcome.Forbidden&&
                (await off.ReconcileAsync(Authority(0))).Outcome==CoordinatorOutcome.Forbidden,"both gates default off");
            var startOff=new DormantLivePaymentCoordinator(Open,registry,new(false,true),new Env(),time);
            Check((await startOff.StartAsync(user.Id,orders[0].Number)).Outcome==CoordinatorOutcome.Forbidden,"initiation kill switch independent");
            Check((await coord.StartAsync(other.Id,orders[0].Number)).Outcome==CoordinatorOutcome.NotFound,"foreign order cannot initiate");
            var forbiddenProd=new DormantLivePaymentCoordinator(Open,registry,new(true,true),new Env{EnvironmentName=Environments.Production},time);
            bool prodBlocked=false;try{await forbiddenProd.StartAsync(user.Id,orders[0].Number);}catch(InvalidOperationException){prodBlocked=true;}
            Check(prodBlocked,"even explicit fixture flags cannot invoke production environment");
            // A real loopback Kestrel host drives HTTP authorization, CSRF,
            // redirect, duplicate callback and receipt ownership checks.
            var builder=WebApplication.CreateBuilder(new WebApplicationOptions{EnvironmentName=Environments.Development});
            builder.WebHost.ConfigureKestrel(k=>k.Listen(IPAddress.Loopback,0));
            builder.Services.AddAntiforgery(o=>o.Cookie.SecurePolicy=CookieSecurePolicy.None);
            builder.Services.AddSingleton<IAuthenticationService>(new FixtureAuth());
            await using var app=builder.Build();
            app.MapGet("/fixture/token",async (HttpContext c,IAntiforgery f)=>
            {
                var auth=await c.AuthenticateAsync(CustomerPhoneAuth.Scheme);
                if(auth.Succeeded)c.User=auth.Principal!;
                return Results.Text(f.GetAndStoreTokens(c).RequestToken!);
            });
            DormantPaymentEndpoints.MapFixture(app,coord);
            await app.StartAsync();
            try
            {
                var baseUrl=app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                using var handler=new HttpClientHandler{AllowAutoRedirect=false};
                using var http=new HttpClient(handler){BaseAddress=new Uri(baseUrl)};
                async Task<string> Token(long owner)
                {
                    using var req=new HttpRequestMessage(HttpMethod.Get,"/fixture/token");
                    req.Headers.Add("X-Fixture-Owner",owner.ToString());
                    var response=await http.SendAsync(req);response.EnsureSuccessStatusCode();return await response.Content.ReadAsStringAsync();
                }
                var token=await Token(user.Id);
                async Task<HttpResponseMessage> StartHttp(long owner,string? csrf,string? extra=null)
                {
                    var fields=new List<KeyValuePair<string,string>>{new("Number",orders[0].Number)};
                    if(csrf is not null)fields.Add(new("__RequestVerificationToken",csrf));
                    if(extra is not null)fields.Add(new("AmountIrr",extra));
                    using var request=new HttpRequestMessage(HttpMethod.Post,"/payments/zarinpal/start"){Content=new FormUrlEncodedContent(fields)};
                    if(owner>0)request.Headers.Add("X-Fixture-Owner",owner.ToString());
                    return await http.SendAsync(request);
                }
                Check((await StartHttp(0,token)).StatusCode==HttpStatusCode.Unauthorized,"HTTP guest initiation refused");
                Check((await StartHttp(user.Id,null)).StatusCode==HttpStatusCode.BadRequest,"HTTP missing antiforgery refused");
                Check((await StartHttp(user.Id,token,"1")).StatusCode==HttpStatusCode.BadRequest,"HTTP client amount refused");
                Check((await StartHttp(other.Id,token)).StatusCode==HttpStatusCode.BadRequest,"antiforgery token bound to authenticated identity");
                var otherToken=await Token(other.Id);
                Check((await StartHttp(other.Id,otherToken)).StatusCode==HttpStatusCode.NotFound,"HTTP cross-owner initiation refused");
                var started=await StartHttp(user.Id,token);
                Check(started.StatusCode==HttpStatusCode.Redirect&&started.Headers.Location?.AbsoluteUri=="https://payment.zarinpal.com/pg/StartPay/"+Authority(0),"HTTP redirect rebuilt from strict authority and fixed provider host");
                var repeat=await StartHttp(user.Id,token);
                Check(repeat.StatusCode==HttpStatusCode.Redirect&&requests==1,"HTTP repeat initiation cannot duplicate gateway request");
                async Task<HttpResponseMessage> Callback(string q)=>await http.GetAsync(DormantPaymentEndpoints.CallbackPath+q);
                Check((await Callback("?Authority="+Authority(0)+"&Authority="+Authority(1)+"&Status=OK")).StatusCode==HttpStatusCode.BadRequest,"duplicate callback authority rejected");
                Check((await Callback("?Authority="+Authority(0)+"&Status=OK&amount=1")).StatusCode==HttpStatusCode.BadRequest,"callback amount injection rejected");
                Check((await Callback("?authority="+Authority(0)+"&Status=OK")).StatusCode==HttpStatusCode.BadRequest,"noncanonical callback parameter rejected");
                Check((await Callback("?Authority="+Authority(0)+"&Status=NOK")).StatusCode==HttpStatusCode.Redirect&&verifies==0,"NOK no verify or release");
                Check((await Callback("?Authority="+Authority(20)+"&Status=OK")).StatusCode==HttpStatusCode.Redirect&&verifies==0,"unknown valid-looking authority never reaches provider");
                var callback=await Callback("?Authority="+Authority(0)+"&Status=OK");
                Check(callback.StatusCode==HttpStatusCode.Redirect&&callback.Headers.Location?.OriginalString=="/customer/orders"&&callback.Headers.CacheControl?.NoStore==true,"callback generic private fixed redirect");
                await Callback("?Authority="+Authority(0)+"&Status=OK");
                Check(verifies==1,"duplicate verified callback replays without another I/O");
                async Task<HttpResponseMessage> Receipt(long owner)
                {
                    using var req=new HttpRequestMessage(HttpMethod.Get,"/payments/receipt/"+orders[0].Number);
                    if(owner>0)req.Headers.Add("X-Fixture-Owner",owner.ToString());return await http.SendAsync(req);
                }
                Check((await Receipt(0)).StatusCode==HttpStatusCode.Unauthorized&&(await Receipt(other.Id)).StatusCode==HttpStatusCode.NotFound,"receipt private to active authenticated owner");
                var receipt=await Receipt(user.Id);using var json=JsonDocument.Parse(await receipt.Content.ReadAsStringAsync());
                Check(receipt.StatusCode==HttpStatusCode.OK&&receipt.Headers.CacheControl?.NoStore==true&&json.RootElement.GetProperty("verified").GetBoolean()&&
                    json.RootElement.GetProperty("goodsIrr").GetInt64()==200000&&json.RootElement.GetProperty("deliveryIrr").GetInt64()==50000&&
                    json.RootElement.GetProperty("payableIrr").GetInt64()==250000&&!json.RootElement.TryGetProperty("authority",out _),"verified private receipt uses immutable amounts, no authority");
            }
            finally{await app.StopAsync();}
            db.ChangeTracker.Clear();
            Check((await db.Orders.SingleAsync(x=>x.Id==orders[0].Id)).Status==OrderStatus.Paid&&
                await db.OrderStatusHistory.CountAsync(x=>x.OrderId==orders[0].Id&&x.Actor==OrderHistoryActor.VerifiedGateway)==1&&
                (await db.InventoryBalances.SingleAsync()).OnHandQuantity==38,"atomic paid history and inventory deduction once");
            foreach(int i in new[]{1,2,3})
            {
                Check((await coord.StartAsync(user.Id,orders[i].Number)).Outcome==CoordinatorOutcome.AuthorityReady,"fixture authority ready");
                Check((await coord.ReconcileAsync(Authority(i))).Outcome==CoordinatorOutcome.Review,"101/mismatch/duplicate receipt requires review");
            }
            var uncertain=await coord.StartAsync(user.Id,orders[4].Number);var before=requests;
            Check(uncertain.Outcome==CoordinatorOutcome.Review&&(await coord.StartAsync(user.Id,orders[4].Number)).Outcome==CoordinatorOutcome.Review&&requests==before,"unknown request never retried");
            await using(var receiptDb=Open())
            {
                var uncertainOrder=await receiptDb.Orders.Include(o=>o.Items).SingleAsync(o=>o.Id==orders[4].Id);
                var paymentView=await OrderPayablePresentation.ReadAsync(receiptDb,uncertainOrder,CancellationToken.None);
                Check(paymentView is {RequestUncertain:true,RequestRejected:false,ReviewRequired:true,CanStart:false,CanCancel:false,Verified:false},
                    "owned receipt presents uncertain payment without retry, cancel or paid success");
            }
            Check((await coord.StartAsync(user.Id,orders[5].Number)).Outcome==CoordinatorOutcome.AuthorityReady,"timeout fixture ready");
            await coord.ReconcileAsync(Authority(5));await coord.ReconcileAsync(Authority(5));
            Check(timeoutCalls==1,"verification cooldown persisted");
            time.Advance(TimeSpan.FromSeconds(31));await coord.ReconcileAsync(Authority(5));
            time.Advance(TimeSpan.FromSeconds(31));Check((await coord.ReconcileAsync(Authority(5))).Outcome==CoordinatorOutcome.Review,"third unknown verify enters review");
            await coord.ReconcileAsync(Authority(5));Check(timeoutCalls==3,"bounded verify attempts cannot be repeated indefinitely");
            Check((await coord.StartAsync(user.Id,orders[6].Number)).Outcome==CoordinatorOutcome.AuthorityReady,"expiry fixture pending");
            Check(!await coord.CancelOwnedAsync(user.Id,orders[6].Number)&&!await coord.CancelOwnedAsync(other.Id,orders[7].Number),"pending payment and foreign owner cannot cancel reservation");
            await using(var c=Open())
            {
                foreach(var o in await c.Orders.Where(x=>x.Id==orders[6].Id||x.Id==orders[7].Id).ToListAsync()){o.ExpiresUtc=now.AddSeconds(1);o.ModifiedUtc=time.GetUtcNow().UtcDateTime;}
                await c.SaveChangesAsync();
            }
            Check(await startOff.SweepExpiredAsync()==2,"expiry sweeps pending attempt to review, releases no-attempt order only");
            db.ChangeTracker.Clear();
            Check((await db.Orders.SingleAsync(x=>x.Id==orders[6].Id)).Status==OrderStatus.Reserved&&
                (await db.Orders.SingleAsync(x=>x.Id==orders[7].Id)).Status==OrderStatus.Expired&&
                (await db.OrderReservations.SingleAsync(x=>x.OrderId==orders[6].Id)).Status==OrderReservationStatus.Held,"potential funds block stock release");
            Check((await coord.StartAsync(user.Id,orders[8].Number)).Outcome==CoordinatorOutcome.AuthorityReady,"rotation fixture ready");
            var rotated=new DormantLivePaymentCoordinator(Open,new OfflineMerchantRegistry(v2,new[]{old,current}),new(false,true),new Env(),time);
            Check((await rotated.ReconcileAsync(Authority(8))).Outcome==CoordinatorOutcome.Applied&&newCalls==0,"initiation disabled; reconciliation uses exact historical merchant");
            Check((await coord.StartAsync(user.Id,orders[9].Number)).Outcome==CoordinatorOutcome.AuthorityReady,"missing historical binding fixture");
            var missing=new DormantLivePaymentCoordinator(Open,new OfflineMerchantRegistry(v2,new[]{current}),new(false,true),new Env(),time);
            Check((await missing.ReconcileAsync(Authority(9))).Outcome==CoordinatorOutcome.Review&&newCalls==0,"missing historical merchant never switches to current");
            Check((await coord.StartAsync(user.Id,orders[10].Number)).Outcome==CoordinatorOutcome.AuthorityReady,"concurrency fixture ready");
            var task=coord.ReconcileAsync(Authority(10));await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await using(var c=Open())
            {
                var pendingAttempt=await c.PaymentAttempts.SingleAsync(x=>x.OrderId==orders[10].Id);
                Check(!await evidenceService.ObserveAsync(admin.Id,pendingAttempt.Id,Guid.NewGuid())&&!await evidenceService.ReleaseReversedAsync(admin.Id,pendingAttempt.Id,Guid.NewGuid(),Guid.NewGuid(),true),"release/inquiry racing verification denied while lease active");
            }
            Check((await coord.ReconcileAsync(Authority(10))).Outcome==CoordinatorOutcome.Busy,"concurrent verify fenced");
            release.TrySetResult();Check((await task).Outcome==CoordinatorOutcome.Applied,"single concurrent verified receipt applied");
            Check((await coord.StartAsync(user.Id,orders[11].Number)).Outcome==CoordinatorOutcome.AuthorityReady,"amount mismatch fixture ready");
            await using(var c=Open())
            {
                var o=await c.Orders.SingleAsync(x=>x.Id==orders[11].Id);o.TotalIrr=200001;o.RetailIrr=200001;await c.SaveChangesAsync();
            }
            before=verifies;Check((await coord.ReconcileAsync(Authority(11))).Outcome==CoordinatorOutcome.Review&&verifies==before,"goods/snapshot mismatch blocks verification");
            var queue=await coord.ReviewsAsync(admin.Id);
            Check(queue.Count>=7&&(await coord.ReviewsAsync(nonAdmin.Id)).Count==0,"manual review queue restricted to administrator role");
            var review=queue.First();var eventId=Guid.NewGuid();
            Check(!await coord.RecordReviewAsync(nonAdmin.Id,review.AttemptId,eventId,PaymentReviewAction.Acknowledged),"nonadmin cannot append audit");
            Check(await coord.RecordReviewAsync(admin.Id,review.AttemptId,eventId,PaymentReviewAction.Acknowledged)&&
                  await coord.RecordReviewAsync(admin.Id,review.AttemptId,eventId,PaymentReviewAction.Acknowledged),"admin review audit idempotent");
            Check(!await coord.RecordReviewAsync(admin.Id,review.AttemptId,eventId,PaymentReviewAction.Escalated),"same audit id cannot change action");
            db.ChangeTracker.Clear();Check(await db.PaymentReviewEvents.CountAsync()==1,"single durable review event, no payment transition");
            var audit=await db.PaymentReviewEvents.SingleAsync();
            bool blocked=false;try{db.PaymentReviewEvents.Remove(audit);await db.SaveChangesAsync();}catch(InvalidOperationException){blocked=true;}
            db.ChangeTracker.Clear();Check(blocked,"review audit immutable");
            Check(await db.Orders.CountAsync(x=>x.Status==OrderStatus.Paid)==3&&await db.OrderStatusHistory.CountAsync(x=>x.Actor==OrderHistoryActor.VerifiedGateway)==3&&
                (await db.InventoryBalances.SingleAsync()).OnHandQuantity==34,"only three verified receipts consume stock, once each");
            var physicalBefore=(await db.InventoryBalances.AsNoTracking().SingleAsync()).OnHandQuantity;
            var reservedBefore=(await db.InventoryBalances.AsNoTracking().SingleAsync()).ReservedQuantity;
            async Task<Guid> AttemptId(int i){await using var c=Open();return await c.PaymentAttempts.Where(x=>x.OrderId==orders[i].Id).Select(x=>x.Id).SingleAsync();}
            async Task<PaymentInquiryEvidence> Latest(Guid attempt)
            {await using var c=Open();return await c.PaymentInquiryEvidence.AsNoTracking().Where(x=>x.PaymentAttemptId==attempt).OrderByDescending(x=>x.RequestedUtc).ThenByDescending(x=>x.Id).FirstAsync();}
            Guid a1=await AttemptId(1),a2=await AttemptId(2),a3=await AttemptId(3),a4=await AttemptId(4),a5=await AttemptId(5),a6=await AttemptId(6),a9=await AttemptId(9),a11=await AttemptId(11);
            Check(!await evidenceService.ObserveAsync(nonAdmin.Id,a1,Guid.NewGuid())&&!await evidenceService.ObserveAsync(admin.Id,a4,Guid.NewGuid()),"nonadmin and unknown request without authority cannot inquire");
            var unavailableEvidence=new PaymentReconciliationEvidenceService(Open,new FixturePaymentAccess(new OfflineMerchantRegistry(v2,new[]{current}),new(false,true),new Env()),time);
            Check(!await unavailableEvidence.ObserveAsync(admin.Id,a9,Guid.NewGuid()),"missing historical merchant blocks inquiry, no substitution");
            var observeId=Guid.NewGuid();var calls=inquiryCalls;
            Check(await evidenceService.ObserveAsync(admin.Id,a1,observeId)&&await evidenceService.ObserveAsync(admin.Id,a1,observeId)&&inquiryCalls==calls+1,"duplicate inquiry operation idempotent");
            var verifiedStatus=await Latest(a1);
            Check(verifiedStatus.Status==ZarinpalInquiryStatus.Verified&&!await evidenceService.ReleaseReversedAsync(admin.Id,a1,verifiedStatus.Id,Guid.NewGuid(),true),"VERIFIED inquiry not payment proof or release proof");
            Check(await evidenceService.ObserveAsync(admin.Id,a3,Guid.NewGuid()),"FAILED status observed");
            var failed=await Latest(a3);
            Check(failed.Status==ZarinpalInquiryStatus.Failed&&!await evidenceService.ReleaseReversedAsync(admin.Id,a3,failed.Id,Guid.NewGuid(),true),"FAILED status alone does not release");
            Check(await evidenceService.ObserveAsync(admin.Id,a2,Guid.NewGuid()),"REVERSED status observed");
            var reverse=await Latest(a2);
            Check(!await evidenceService.ReleaseReversedAsync(admin.Id,a2,verifiedStatus.Id,Guid.NewGuid(),true)&&
                !await evidenceService.ReleaseReversedAsync(nonAdmin.Id,a2,reverse.Id,Guid.NewGuid(),true)&&
                !await evidenceService.ReleaseReversedAsync(admin.Id,a2,reverse.Id,Guid.NewGuid(),false),"wrong evidence, nonadmin, unconfirmed release refused");
            var resolution=Guid.NewGuid();
            var released=await Task.WhenAll(evidenceService.ReleaseReversedAsync(admin.Id,a2,reverse.Id,resolution,true),evidenceService.ReleaseReversedAsync(admin.Id,a2,reverse.Id,resolution,true));
            Check(released.All(x=>x)&&!await evidenceService.ReleaseReversedAsync(admin.Id,a2,reverse.Id,Guid.NewGuid(),true),"concurrent duplicate release idempotent; another operation cannot release twice");
            db.ChangeTracker.Clear();
            Check((await db.Orders.SingleAsync(x=>x.Id==orders[2].Id)).Status==OrderStatus.Cancelled&&
                (await db.OrderReservations.SingleAsync(x=>x.OrderId==orders[2].Id)).Status==OrderReservationStatus.Released&&
                await db.PaymentReviewResolutions.CountAsync()==1&&
                (await db.InventoryBalances.AsNoTracking().SingleAsync()).OnHandQuantity==physicalBefore&&
                (await db.InventoryBalances.AsNoTracking().SingleAsync()).ReservedQuantity==reservedBefore-2,
                "resolution evidence, cancellation, history and stock release atomic; no physical deduction or refund");
            var observationTask=evidenceService.ObserveAsync(admin.Id,a5,Guid.NewGuid());
            await inquiryEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));var pending=await Latest(a5);
            Check(!await evidenceService.ReleaseReversedAsync(admin.Id,a5,pending.Id,Guid.NewGuid(),true)&&
                !await evidenceService.ObserveAsync(admin.Id,a5,Guid.NewGuid()),"in-flight inquiry cannot release or duplicate I/O");
            inquiryRelease.TrySetResult();Check(await observationTask,"inquiry completes durable status");
            var stale=await Latest(a5);
            Check(await evidenceService.ObserveAsync(admin.Id,a6,Guid.NewGuid()),"first matching status observed");
            var earlier=await Latest(a6);
            time.Advance(TimeSpan.FromSeconds(31));contradictory=true;
            Check(await evidenceService.ObserveAsync(admin.Id,a6,Guid.NewGuid()),"new contradictory status observed");
            var latest=await Latest(a6);
            Check(latest.Status==ZarinpalInquiryStatus.Paid&&!await evidenceService.ReleaseReversedAsync(admin.Id,a6,earlier.Id,Guid.NewGuid(),true)&&
                !await evidenceService.ReleaseReversedAsync(admin.Id,a6,latest.Id,Guid.NewGuid(),true),"older reversed evidence superseded by later contradictory status");
            Check(await evidenceService.ObserveAsync(admin.Id,a11,Guid.NewGuid()),"mismatch fixture inquiry observed");
            var mismatch=await Latest(a11);
            Check(!await evidenceService.ReleaseReversedAsync(admin.Id,a11,mismatch.Id,Guid.NewGuid(),true),"frozen payable mismatch prevents release");
            time.Advance(TimeSpan.FromMinutes(6));
            Check(!await evidenceService.ReleaseReversedAsync(admin.Id,a5,stale.Id,Guid.NewGuid(),true),"stale reversal observation holds stock");
            time.Advance(TimeSpan.FromMinutes(30));
            Check(!await evidenceService.ObserveAsync(admin.Id,a6,Guid.NewGuid()),"outside documented inquiry window no provider request");
            var resolutionRow=await db.PaymentReviewResolutions.SingleAsync();bool immutable=false;
            try{db.PaymentReviewResolutions.Remove(resolutionRow);await db.SaveChangesAsync();}catch(InvalidOperationException){immutable=true;}
            db.ChangeTracker.Clear();Check(immutable,"resolution audit immutable");
            var inquiryRow=await db.PaymentInquiryEvidence.SingleAsync(x=>x.Id==reverse.Id);immutable=false;
            try{db.PaymentInquiryEvidence.Remove(inquiryRow);await db.SaveChangesAsync();}catch(InvalidOperationException){immutable=true;}
            db.ChangeTracker.Clear();Check(immutable,"inquiry evidence immutable");
            Check(await db.Orders.CountAsync(x=>x.Status==OrderStatus.Paid)==3&&await db.PaymentReviewResolutions.CountAsync()==1,"only verified receipts paid; only matching fresh reversal released");
            // Fulfillment tests use the real verified coordinator-generated
            // receipts already present here; no production fake-payment path.
            async Task<bool> Advance(long actor,long orderId,Guid op,Guid? revision,OrderFulfillmentState state,string? carrier=null,string? tracking=null,bool confirmed=true)
            {
                await using var c=Open();
                return await new OrderFulfillmentService(c,time).AdvanceAsync(actor,orderId,op,revision,state,carrier,tracking,confirmed);
            }
            var shipped=orders[0].Id;var pack=Guid.NewGuid();
            var beforePhysical=(await db.InventoryBalances.AsNoTracking().SingleAsync()).OnHandQuantity;
            var beforeReserved=(await db.InventoryBalances.AsNoTracking().SingleAsync()).ReservedQuantity;
            var beforePayment=await db.PaymentAttempts.CountAsync();var beforeSales=await db.InventoryTransactions.CountAsync();
            Check(!await Advance(nonAdmin.Id,shipped,pack,null,OrderFulfillmentState.Packing)&&
                !await Advance(admin.Id,orders[1].Id,Guid.NewGuid(),null,OrderFulfillmentState.Packing)&&
                !await Advance(admin.Id,orders[2].Id,Guid.NewGuid(),null,OrderFulfillmentState.Packing)&&
                !await Advance(admin.Id,shipped,pack,null,OrderFulfillmentState.Packing,confirmed:false)&&
                !await Advance(admin.Id,shipped,Guid.NewGuid(),null,OrderFulfillmentState.Delivered),"fulfillment denies nonadmin, held/reversed orders, unconfirmed and skipped transitions");
            var packs=await Task.WhenAll(Advance(admin.Id,shipped,pack,null,OrderFulfillmentState.Packing),Advance(admin.Id,shipped,pack,null,OrderFulfillmentState.Packing));
            Check(packs.All(x=>x)&&!await Advance(admin.Id,shipped,Guid.NewGuid(),null,OrderFulfillmentState.Packing),"concurrent packing exactly-once and duplicate idempotent");
            var dispatch=Guid.NewGuid();
            Check(!await Advance(admin.Id,shipped,dispatch,null,OrderFulfillmentState.Dispatched,"حمل واقعی","1234")&&
                !await Advance(admin.Id,shipped,dispatch,pack,OrderFulfillmentState.ReadyForPickup)&&
                !await Advance(admin.Id,shipped,dispatch,pack,OrderFulfillmentState.Dispatched,"", "1234")&&
                !await Advance(admin.Id,shipped,dispatch,pack,OrderFulfillmentState.Dispatched,"حمل واقعی","https://example.invalid")&&
                !await Advance(admin.Id,shipped,dispatch,pack,OrderFulfillmentState.Dispatched,"<script>","1234"),
                "stale revision, cross-mode transition, missing and unsafe tracking text refused");
            Check(await Advance(admin.Id,shipped,dispatch,pack,OrderFulfillmentState.Dispatched,"حمل واقعی","TRACK-۱۲۳۴")&&
                await Advance(admin.Id,shipped,dispatch,pack,OrderFulfillmentState.Dispatched,"حمل واقعی","TRACK-1234")&&
                !await Advance(admin.Id,shipped,dispatch,pack,OrderFulfillmentState.Dispatched,"حمل واقعی","OTHER-1234"),
                "exact tracking normalized; duplicate operation cannot change evidence");
            Check(await Advance(admin.Id,shipped,Guid.NewGuid(),dispatch,OrderFulfillmentState.Delivered)&&
                !await Advance(admin.Id,shipped,Guid.NewGuid(),dispatch,OrderFulfillmentState.Delivered),"delivery terminal and immutable");
            db.ChangeTracker.Clear();
            Check(await db.OrderFulfillmentEvents.CountAsync()==3&&
                (await db.InventoryBalances.AsNoTracking().SingleAsync()).OnHandQuantity==beforePhysical&&
                (await db.InventoryBalances.AsNoTracking().SingleAsync()).ReservedQuantity==beforeReserved&&
                await db.PaymentAttempts.CountAsync()==beforePayment&&await db.InventoryTransactions.CountAsync()==beforeSales&&
                (await db.Orders.SingleAsync(x=>x.Id==shipped)).Status==OrderStatus.Paid,"fulfillment has no financial or stock side effects");
            // A second actual paid receipt is created through the fake-handler
            // coordinator with zero-fee pickup, not through the shipping service.
            var pickupTime=time.GetUtcNow().UtcDateTime;
            var pickupMethod=new DeliveryMethod{Name="Fixture pickup",Kind=DeliveryMethodKind.Pickup,FeeIrr=0,ZeroFeeConfirmed=true,
                Nationwide=true,IsEnabled=true,Instructions="Fixture pickup instructions",ModifiedByAdminId=admin.Id};
            var pickup=Make();pickup.CreatedUtc=pickupTime;pickup.ModifiedUtc=pickupTime;pickup.ExpiresUtc=pickupTime.AddMinutes(30);
            db.AddRange(pickupMethod,pickup);await db.SaveChangesAsync();
            var pickupApproval=new DeliveryCheckoutApproval(user.Id,pickup.OperationId,30,new string('C',64),address.Id,Convert.ToBase64String(address.RowVersion),
                pickupMethod.Id,Convert.ToBase64String(pickupMethod.RowVersion),pickupMethod.Name,pickupMethod.Kind,"زنجان","زنجان",pickupMethod.Instructions,
                200000,0,200000,pickupTime,pickupTime.AddMinutes(15));
            db.OrderDeliverySnapshots.Add(OrderDeliverySnapshot.Create(pickup,pickupApproval,pickupTime));
            await using(var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable))
            {
                await OrderSettingsService.LockAsync(db,ct);
                Check(await new InventoryService(db).ReserveOrderAsync(pickup,pickupTime,ct),"pickup fixture reserve actually held");
                await db.SaveChangesAsync();await tx.CommitAsync();
            }
            var zibalVersion=Guid.NewGuid();var pickupTransport=new OfflinePaymentTransport(zibalVersion,
                (amount,number,_)=>Task.FromResult(amount==200000&&number==pickup.Number?new ZarinpalRequestResult(ZarinpalRequestState.ReadyToRedirect,100,"123456789012",new Uri("https://example.invalid/fixture")):new ZarinpalRequestResult(ZarinpalRequestState.Indeterminate)),
                (amount,authority,_)=>Task.FromResult(amount==200000&&authority=="123456789012"?new ZarinpalVerifyResult(ZarinpalVerifyState.Verified,100,30001,amount):new ZarinpalVerifyResult(ZarinpalVerifyState.Indeterminate)),null,ZarinpalMode.ZibalLive);
            var pickupCoordinator=new DormantLivePaymentCoordinator(Open,new OfflineMerchantRegistry(zibalVersion,new[]{pickupTransport}),new(true,true),new Env(),time);
            Check((await pickupCoordinator.StartAsync(user.Id,pickup.Number)).Outcome==CoordinatorOutcome.AuthorityReady&&
                (await pickupCoordinator.ReconcileAsync("123456789012")).Outcome==CoordinatorOutcome.Forbidden&&
                (await pickupCoordinator.ReconcileAsync("123456789012",mode:ZarinpalMode.ZibalLive)).Outcome==CoordinatorOutcome.Applied&&
                (await pickupCoordinator.ReconcileAsync("123456789012",mode:ZarinpalMode.ZibalLive)).Outcome==CoordinatorOutcome.Applied,"actual Zibal zero-fee pickup verified and consumed fixture");
            var pickupPhysical=(await db.InventoryBalances.AsNoTracking().SingleAsync()).OnHandQuantity;
            var pickupPack=Guid.NewGuid();var ready=Guid.NewGuid();
            Check(await Advance(admin.Id,pickup.Id,pickupPack,null,OrderFulfillmentState.Packing)&&
                !await Advance(admin.Id,pickup.Id,ready,pickupPack,OrderFulfillmentState.Dispatched,"حمل واقعی","1234")&&
                !await Advance(admin.Id,pickup.Id,ready,pickupPack,OrderFulfillmentState.ReadyForPickup,"حمل واقعی","1234")&&
                await Advance(admin.Id,pickup.Id,ready,pickupPack,OrderFulfillmentState.ReadyForPickup)&&
                await Advance(admin.Id,pickup.Id,Guid.NewGuid(),ready,OrderFulfillmentState.Collected),"pickup separate path with no carrier/tracking or fake dispatch");
            db.ChangeTracker.Clear();
            Check(await db.OrderFulfillmentEvents.CountAsync()==6&&(await db.InventoryBalances.AsNoTracking().SingleAsync()).OnHandQuantity==pickupPhysical&&
                (await db.Orders.SingleAsync(x=>x.Id==pickup.Id)).Status==OrderStatus.Paid,"pickup no second deduction");
            var already=Make();already.CreatedUtc=pickupTime;already.ModifiedUtc=pickupTime;already.ExpiresUtc=pickupTime.AddMinutes(30);
            db.Orders.Add(already);await db.SaveChangesAsync();
            var alreadyApproval=pickupApproval with {OperationId=already.OperationId};
            db.OrderDeliverySnapshots.Add(OrderDeliverySnapshot.Create(already,alreadyApproval,pickupTime));
            await using(var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable))
            {
                await OrderSettingsService.LockAsync(db,ct);
                Check(await new InventoryService(db).ReserveOrderAsync(already,pickupTime,ct),"Zibal 201 fixture reserve actually held");
                await db.SaveChangesAsync();await tx.CommitAsync();
            }
            var alreadyTransport=new OfflinePaymentTransport(zibalVersion,
                (_,_,_)=>Task.FromResult(new ZarinpalRequestResult(ZarinpalRequestState.ReadyToRedirect,100,"123456789013",new Uri("https://example.invalid/fixture"))),
                (_,_,_)=>Task.FromResult(new ZarinpalVerifyResult(ZarinpalVerifyState.AlreadyVerified,201)),null,ZarinpalMode.ZibalLive);
            var alreadyCoordinator=new DormantLivePaymentCoordinator(Open,new OfflineMerchantRegistry(zibalVersion,new[]{alreadyTransport}),new(true,true),new Env(),time);
            Check((await alreadyCoordinator.StartAsync(user.Id,already.Number)).Outcome==CoordinatorOutcome.AuthorityReady&&
                (await alreadyCoordinator.ReconcileAsync("123456789013",mode:ZarinpalMode.ZibalLive)).Outcome==CoordinatorOutcome.Review&&
                !await alreadyCoordinator.CancelOwnedAsync(user.Id,already.Number),"Zibal 201 stays manual review and reservation held");
            db.ChangeTracker.Clear();
            Check((await db.Orders.SingleAsync(x=>x.Id==already.Id)).Status==OrderStatus.Reserved&&
                (await db.OrderReservations.SingleAsync(x=>x.OrderId==already.Id)).Status==OrderReservationStatus.Held&&
                (await db.InventoryBalances.AsNoTracking().SingleAsync()).OnHandQuantity==pickupPhysical,"Zibal 201 no paid or stock mutation");
            // A paid-looking row with altered consumed reservation no longer
            // satisfies the proof gate; restore only this synthetic row.
            var badPaid=orders[8].Id;
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.OrderReservations SET Quantity=1 WHERE OrderId={badPaid}");
            Check(!await Advance(admin.Id,badPaid,Guid.NewGuid(),null,OrderFulfillmentState.Packing),"mismatched consumed quantity blocks fulfillment");
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.OrderReservations SET Quantity=2 WHERE OrderId={badPaid}");
            var shipmentEvent=await db.OrderFulfillmentEvents.FirstAsync();bool shipmentImmutable=false;
            try{db.OrderFulfillmentEvents.Remove(shipmentEvent);await db.SaveChangesAsync();}catch(InvalidOperationException){shipmentImmutable=true;}
            db.ChangeTracker.Clear();Check(shipmentImmutable,"fulfillment audit append-only");
            await db.GetService<IMigrator>().MigrateAsync("20270101130000_AddZibalPaymentMode");
            bool rollbackBlocked=false;
            try{await db.GetService<IMigrator>().MigrateAsync("20270101120000_AddOrderFulfillmentEvents");}catch(Microsoft.Data.SqlClient.SqlException){rollbackBlocked=true;}
            Check(rollbackBlocked&&(await db.Database.GetAppliedMigrationsAsync()).Count()==22&&await db.OrderFulfillmentEvents.CountAsync()==6,"downgrade refuses existing Zibal evidence");
            await db.Database.ExecuteSqlRawAsync("DBCC CHECKDB WITH NO_INFOMSGS");

        }
        finally{await db.Database.EnsureDeletedAsync();}
    }
}
