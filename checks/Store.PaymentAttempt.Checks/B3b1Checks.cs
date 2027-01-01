using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using System.Security.Claims;
using Store.Data;
using Store.Services;
using Store.Services.Payments;

internal static class B3b1Checks
{
    private static void Check(bool truth,string label)
    {if(!truth)throw new Exception("FAIL B3b1: "+label);Console.WriteLine("PASS B3b1: "+label);}
    private sealed class Env:IWebHostEnvironment
    {
        public string EnvironmentName {get;set;}=Environments.Development;
        public string ApplicationName {get;set;}="Store.PaymentAttempt.Checks";
        public string WebRootPath {get;set;}="";
        public IFileProvider WebRootFileProvider {get;set;}=new NullFileProvider();
        public string ContentRootPath {get;set;}="";
        public IFileProvider ContentRootFileProvider {get;set;}=new NullFileProvider();
    }
    private sealed class Auth(long id):IAuthenticationService
    {
        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context,string? scheme)
        {
            if(id<=0||scheme!=CustomerPhoneAuth.Scheme)return Task.FromResult(AuthenticateResult.NoResult());
            var principal=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(CustomerPhoneAuth.CustomerClaim,id.ToString())},scheme));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal,scheme)));
        }
        public Task ChallengeAsync(HttpContext context,string? scheme,AuthenticationProperties? properties)=>throw new NotSupportedException();
        public Task ForbidAsync(HttpContext context,string? scheme,AuthenticationProperties? properties)=>throw new NotSupportedException();
        public Task SignInAsync(HttpContext context,string? scheme,ClaimsPrincipal principal,AuthenticationProperties? properties)=>throw new NotSupportedException();
        public Task SignOutAsync(HttpContext context,string? scheme,AuthenticationProperties? properties)=>throw new NotSupportedException();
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
            await db.GetService<IMigrator>().MigrateAsync("20270101050000_AddDeliveryMethods");
            Check((await db.Database.GetAppliedMigrationsAsync()).Count()==16,"exact delivery predecessor");
            var user=new Customer{Phone="+989120000061",Name="Private Fixture"};
            var other=new Customer{Phone="+989120000062"};
            var product=new Product{PersianName="Fixture",Slug="b3b1-fixture",IsPublished=true};
            var warehouse=new Warehouse{Name="Fixture",Code="B3B1"};
            var category=new Category{DisplayName="Fixture",Slug="b3b1-category"};
            var admin=new AdminUser{UserName="B3B1-fixture"};
            await db.Database.ExecuteSqlInterpolatedAsync($"INSERT dbo.Products(PersianName,Slug,IsPublished,IsActive,IsArchived,CreatedUtc,ModifiedUtc) VALUES({product.PersianName},{product.Slug},1,1,0,SYSUTCDATETIME(),SYSUTCDATETIME())");
            product.Id=await db.Database.SqlQuery<long>($"SELECT Id AS [Value] FROM dbo.Products WHERE Slug={product.Slug}").SingleAsync();
            db.AddRange(user,other,warehouse,admin,category);await db.SaveChangesAsync();
            db.ProductCategories.Add(new ProductCategory{ProductId=product.Id,CategoryId=category.Id});
            await db.SaveChangesAsync();
            var variant=new ProductVariant{ProductId=product.Id,Sku="B3B1",RetailPriceIrr=110000};
            var address=new CustomerAddress{CustomerId=user.Id,Title="fixture",RecipientName="fixture",RecipientPhone=user.Phone,
                Province="زنجان",City="زنجان",AddressLine="fixture",PostalCode="1234567890"};
            var foreign=new CustomerAddress{CustomerId=other.Id,Title="fixture",RecipientName="fixture",RecipientPhone=other.Phone,
                Province="زنجان",City="زنجان",AddressLine="fixture",PostalCode="1234567891"};
            var cartRow=new Cart{CustomerId=user.Id,Status=CartStatus.Active};
            db.AddRange(variant,address,foreign,cartRow);await db.SaveChangesAsync();
            db.InventoryBalances.Add(new InventoryBalance{ProductVariantId=variant.Id,WarehouseId=warehouse.Id,OnHandQuantity=20,ReservedQuantity=0});
            db.CartItems.Add(new CartItem{CartId=cartRow.Id,ProductVariantId=variant.Id,Quantity=2});
            // Only one bounded tier; the two-unit checkout must continue it,
            // not revert to the different base price.
            db.PriceTiers.Add(new PriceTier{ProductVariantId=variant.Id,MinimumQuantity=1,MaximumQuantity=1,PriceIrr=100000});
            await db.SaveChangesAsync();
            var method=new DeliveryMethod{ Name="Fixed fixture",Kind=DeliveryMethodKind.FixedFee,FeeIrr=50000,IsEnabled=true,Nationwide=true,ModifiedByAdminId=admin.Id };
            var manual=new DeliveryMethod{ Name="Manual fixture",Kind=DeliveryMethodKind.ManualQuote,IsEnabled=true,Nationwide=true,ModifiedByAdminId=admin.Id };
            var pickup=new DeliveryMethod{ Name="Pickup fixture",Kind=DeliveryMethodKind.Pickup,FeeIrr=0,ZeroFeeConfirmed=true,Instructions="Fixture only",IsEnabled=true,Nationwide=true,ModifiedByAdminId=admin.Id };
            var disabled=new DeliveryMethod{ Name="Disabled fixture",Kind=DeliveryMethodKind.FixedFee,FeeIrr=1000,IsEnabled=false,Nationwide=true,ModifiedByAdminId=admin.Id };
            var cap=new DeliveryMethod{ Name="Over cap fixture",Kind=DeliveryMethodKind.FixedFee,FeeIrr=1000000000,IsEnabled=true,Nationwide=true,ModifiedByAdminId=admin.Id };
            db.AddRange(method,manual,pickup,disabled,cap);await db.SaveChangesAsync();
            var methodRevision=method.RowVersion.ToArray();
            await db.Database.MigrateAsync();
            Check(!db.Database.HasPendingModelChanges()&&(await db.Database.GetAppliedMigrationsAsync()).Count()==25,"snapshot and twenty-five-migration history agree");
            db.ChangeTracker.Clear();
            Check(await db.OrderDeliverySnapshots.CountAsync()==0&&await db.DeliveryMethods.CountAsync()==5&&
                (await db.DeliveryMethods.SingleAsync(x=>x.Id==method.Id)).RowVersion.SequenceEqual(methodRevision),"additive migration preserves populated delivery settings");
            db.ChangeTracker.Clear();
            string approvedDigest;
            await using(var policyTx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct))
            {
                var captured=await ApprovedPricePolicy.CaptureAsync(db,ct);
                using var policyDocument=System.Text.Json.JsonDocument.Parse(captured.Document);
                Check(policyDocument.RootElement.GetProperty("Version").GetInt32()==3&&policyDocument.RootElement.GetProperty("PricingRule").GetString()!.Contains("LastEffectiveTierContinues"),"approved policy explicitly binds tail semantics");
                approvedDigest=captured.Digest;
                await policyTx.CommitAsync(ct);
            }
            Check(await ApprovedPricePolicy.MatchesAsync(db,approvedDigest,ct),"reviewed product and delivery policy matches protected digest");
            Check(!await ApprovedPricePolicy.MatchesAsync(db,null,ct),"missing independent price policy fails closed");
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.Products SET MinimumOrderQuantity=3 WHERE Id={product.Id}",ct);
            Check(!await ApprovedPricePolicy.MatchesAsync(db,approvedDigest,ct),"direct database minimum order tamper fails protected pricing policy");
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.Products SET MinimumOrderQuantity=1 WHERE Id={product.Id}",ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.ProductVariants SET RetailPriceIrr=1000 WHERE Id={variant.Id}",ct);
            Check(!await ApprovedPricePolicy.MatchesAsync(db,approvedDigest,ct),"direct database retail price mutation fails protected policy");
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.ProductVariants SET RetailPriceIrr=110000 WHERE Id={variant.Id}",ct);
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.DeliveryMethods SET FeeIrr=1000 WHERE Id={method.Id}",ct);
            Check(!await ApprovedPricePolicy.MatchesAsync(db,approvedDigest,ct),"direct database delivery fee mutation fails protected policy");
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.DeliveryMethods SET FeeIrr=50000 WHERE Id={method.Id}",ct);
            Check(await ApprovedPricePolicy.MatchesAsync(db,approvedDigest,ct),"same explicitly reviewed business policy accepted despite metadata rowversion change");
            var protection=new EphemeralDataProtectionProvider();
            var env=new Env();
            using var customerServices=new ServiceCollection().AddSingleton<IAuthenticationService>(new Auth(user.Id)).BuildServiceProvider();
            using var otherServices=new ServiceCollection().AddSingleton<IAuthenticationService>(new Auth(other.Id)).BuildServiceProvider();
            using var guestServices=new ServiceCollection().AddSingleton<IAuthenticationService>(new Auth(0)).BuildServiceProvider();
            HttpContext Context(string? cookie=null,IServiceProvider? services=null)
            {
                var ctx=new DefaultHttpContext{RequestServices=services??customerServices};
                if(cookie is not null)ctx.Request.Headers.Cookie=cookie;
                return ctx;
            }
            DeliveryCheckoutFoundation Service(KhatoonDbContext c,Env? useEnv=null)
            {
                var environment=useEnv??env;var session=new CartSession(protection,environment);
                var inventory=new InventoryService(c);
                return new(c,new CartService(c,session,inventory,new PricingService()),session,new CartPriceReview(protection,environment),
                    new DeliveryCheckoutToken(protection),new OrderSettingsService(c),new DeliveryQuoteService(c),new DeliveryMethodService(c),inventory,environment);
            }
            async Task<string> Baseline()
            {
                await using var c=Open();var ctx=Context();var session=new CartSession(protection,env);
                var view=await new CartService(c,session,new InventoryService(c),new PricingService()).ReadAsync(ctx,ct);
                Check(view.Amounts?.TotalIrr==200000&&view.Lines.Single().UnitIrr==100000&&view.Lines.Single().RetailIrr==100000&&!view.NeedsReview,"actual cart uses derived last-tier and default minimum reference instead of base price");
                new CartPriceReview(protection,env).Observe(ctx,view);
                return ctx.Response.Headers.SetCookie.Single()!.Split(';')[0];
            }
            string cookie=await Baseline();
            async Task<(DeliveryQuoteResult? Quote,string? Token)> Preview(long methodId,long? addressId=null,string? baseline=null,IServiceProvider? services=null)
            {
                await using var c=Open();
                return await Service(c).PreviewAsync(Context(baseline??cookie,services),addressId??address.Id,methodId,ct);
            }
            async Task<OrderResult> Place(string? token,string? baseline=null,IServiceProvider? services=null)
            {await using var c=Open();return await Service(c).PlaceAsync(Context(baseline??cookie,services),token,ct);}
            Check((await Preview(manual.Id)).Quote is DeliveryManualQuote&&(await Preview(manual.Id)).Token is null,"manual quote cannot create approval");
            Check((await Preview(disabled.Id)).Token is null,"disabled delivery blocked");
            Check((await Preview(method.Id,foreign.Id)).Token is null,"foreign address blocked");
            Check((await Preview(method.Id,services:guestServices)).Token is null,"guest blocked");
            Check((await Preview(cap.Id)).Token is null,"provider cap blocks exact known but unpayable amount");
            var pick=await Preview(pickup.Id);
            Check(pick.Quote is DeliveryPayableQuote{FeeIrr:0,PayableIrr:200000}&&pick.Token is not null,"explicit pickup zero permitted");
            var first=await Preview(method.Id);
            Check(first.Quote is DeliveryPayableQuote{FeeIrr:50000,PayableIrr:250000}&&first.Token is not null,"exact goods plus fee quote and approval token");
            var token=first.Token!;
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.Products SET MinimumOrderQuantity=2 WHERE Id={product.Id}",ct);
            Check((await Place(token)).Outcome==OrderOutcome.Conflict,"changed minimum invalidates stale checkout approval even when quantity remains sufficient");
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.Products SET MinimumOrderQuantity=3 WHERE Id={product.Id}",ct);
            Check((await Preview(method.Id)).Token is null&&(await Place(token)).Outcome==OrderOutcome.Conflict,"quantity below new minimum blocks quote and reservation");
            Check(await db.Orders.CountAsync()==0&&await db.OrderReservations.CountAsync()==0&&await db.CartItems.CountAsync()==1,"below minimum keeps cart and creates no holds");
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.Products SET MinimumOrderQuantity=1 WHERE Id={product.Id}",ct);
            Check((await Place(token+"tamper")).Outcome==OrderOutcome.Invalid,"tampered token rejected");
            Check((await Place(token,services:otherServices)).Outcome==OrderOutcome.Invalid,"token bound to authenticated owner");
            Check((await Place(token,services:guestServices)).Outcome==OrderOutcome.Forbidden,"guest cannot place order");
            var v3=new DeliveryCheckoutToken(protection);
            var approved=v3.Read(token,user.Id,DateTime.UtcNow)!;
            Check(v3.Read(token,user.Id,approved.ExpiresUtc) is null,"expired quote rejected without extending expiry");
            await using(var c=Open())
            {
                var legacy=new OrderCheckoutToken(protection);var ses=new CartSession(protection,env);
                var view=await new CartService(c,ses,new InventoryService(c),new PricingService()).ReadAsync(Context(cookie),ct);
                Check((await Service(c).PlaceAsync(Context(cookie),legacy.Create(user.Id,view,30),ct)).Outcome==OrderOutcome.Invalid,"legacy rehearsal token cannot cross purposes");
                Check((await Service(c,new Env{EnvironmentName=Environments.Production}).PlaceAsync(Context(cookie),token,ct)).Outcome==OrderOutcome.Forbidden,"normal production hard off");
            }
            async Task UpdateFee(long fee)
            {
                await using var c=Open();var d=new DeliveryMethodService(c);
                var view=await d.ReadAsync(method.Id,ct)??throw new Exception("Missing fixture method");
                var input=DeliveryMethodService.Input(view);input.FeeToman=(fee/10).ToString();
                Check((await d.SaveAsync(input,admin.Id,ct)).Outcome==DeliverySaveOutcome.Saved,"real admin quote revision update");
            }
            await UpdateFee(60000);
            Check((await Place(token)).Outcome==OrderOutcome.Conflict,"stale fee/revision rejected");
            token=(await Preview(method.Id)).Token!;
            await using(var c=Open())
            {
                var row=await c.CustomerAddresses.SingleAsync(x=>x.Id==address.Id);
                row.AddressLine="updated fixture";await c.SaveChangesAsync();
            }
            Check((await Place(token)).Outcome==OrderOutcome.Conflict,"stale address revision rejected");
            token=(await Preview(method.Id)).Token!;
            await using(var c=Open())
            {
                var row=await c.Carts.SingleAsync(x=>x.Id==cartRow.Id);
                CartService.Touch(c,row,DateTime.UtcNow);await c.SaveChangesAsync();
            }
            Check((await Place(token)).Outcome==OrderOutcome.Conflict,"stale cart revision rejected regardless of amount");
            Check(await db.Orders.CountAsync()==0&&await db.OrderDeliverySnapshots.CountAsync()==0&&await db.PaymentAttempts.CountAsync()==0,"all rejected paths leave no orders/snapshots/attempts");
            token=(await Preview(method.Id)).Token!;
            var competing=(await Preview(method.Id)).Token!;
            var results=await Task.WhenAll(Place(token),Place(token));
            Check(results.All(x=>x.Outcome==OrderOutcome.Saved)&&results[0].Number==results[1].Number,"concurrent identical approval idempotent");
            Check((await Place(competing)).Outcome==OrderOutcome.Conflict,"different approval cannot consume already cleared cart");
            db.ChangeTracker.Clear();
            var order=await db.Orders.Include(o=>o.Items).SingleAsync();
            var snap=await db.OrderDeliverySnapshots.SingleAsync();
            Check(!order.IsRehearsal&&order.Status==OrderStatus.Reserved&&order.TotalIrr==200000&&snap.DeliveryFeeIrr==60000&&snap.PayableIrr==260000,"frozen payable does not rewrite merchandise total");
            Check(await db.CartItems.CountAsync()==0&&await db.OrderItems.CountAsync()==1&&await db.OrderStatusHistory.CountAsync()==1&&
                await db.OrderReservations.CountAsync()==1&&(await db.InventoryBalances.SingleAsync()).ReservedQuantity==2,"exact one reservation/cart clear/history; no inventory deduction");
            await UpdateFee(80000);
            Check(await FrozenOrderPayable.ReadAsync(db,order,ct)==260000,"later fee change cannot alter frozen payable");
            var merchant=Guid.NewGuid();var attempt=PaymentAttempt.CreateBoundLive(order,snap,user.Id,Guid.NewGuid(),merchant,DateTime.UtcNow);
            Check(attempt.AmountIrr==260000&&attempt.MerchantVersion==merchant&&attempt.State==PaymentAttemptState.Created,"live-shaped attempt factory uses only immutable amount; not stored or sent");
            bool rejected=false;try{PaymentAttempt.Create(order,user.Id,Guid.NewGuid(),ZarinpalMode.Live,DateTime.UtcNow);}catch(InvalidOperationException){rejected=true;}
            Check(rejected,"legacy factory cannot produce a live amount without snapshot");
            rejected=false;try{PaymentAttempt.CreateBoundLive(order,null,user.Id,Guid.NewGuid(),merchant,DateTime.UtcNow);}catch(InvalidOperationException){rejected=true;}
            Check(rejected,"missing snapshot refused");
            rejected=false;try{db.OrderDeliverySnapshots.Remove(snap);await db.SaveChangesAsync();}catch(InvalidOperationException){rejected=true;}db.ChangeTracker.Clear();
            Check(rejected,"ORM immutable snapshot cannot be deleted");
            rejected=false;try{await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.OrderDeliverySnapshots SET PayableIrr=1 WHERE OrderId={order.Id}");}catch(Microsoft.Data.SqlClient.SqlException){rejected=true;}
            Check(rejected,"SQL exact payable amount check");
            // Independently keyed snapshots cannot be recreated from a database digest.
            var integrity=PaymentIntegrity.FromConfiguration(new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string,string?>{["Payments:Integrity:SigningKey"]=Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32))}).Build())!;
            Check(await FrozenOrderPayable.ReadAsync(db,order,ct,integrity) is null,"legacy unkeyed approval digest cannot authorize live payment");
            var seal=integrity.SignOrder(order,snap);
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.OrderDeliverySnapshots SET ApprovalDigest={seal} WHERE OrderId={order.Id}");
            Check(await FrozenOrderPayable.ReadAsync(db,order,ct,integrity)==260000,"independent order integrity seal verifies original approved amount");
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.OrderItems SET ProductName=N'Changed fixture' WHERE OrderId={order.Id}");
            Check(await FrozenOrderPayable.ReadAsync(db,order,ct,integrity) is null,"direct alteration of order contents fails sealed order validation");
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.OrderItems SET ProductName=N'Fixture' WHERE OrderId={order.Id}");
            Check(await FrozenOrderPayable.ReadAsync(db,order,ct,integrity)==260000,"restored exact order contents satisfy original seal");
            Check(await db.PaymentAttempts.CountAsync()==0&&await db.Orders.CountAsync()==1,"no payment attempt written and no gateway called");
            // Exercise the real coordinator with a random test-only key and
            // offline Zibal transport, not a real merchant or bank.
            var version=Guid.NewGuid();var requests=0;var verifications=0;
            const string authority="987654321";
            var transport=new OfflinePaymentTransport(version,(amount,number,cancel)=>
            {
                requests++;Check(amount==260000&&number==order.Number,"sealed integer IRR delivered to offline Zibal adapter");
                return Task.FromResult(new ZarinpalRequestResult(ZarinpalRequestState.ReadyToRedirect,100,authority));
            },(amount,auth,cancel)=>
            {
                verifications++;Check(amount==260000&&auth==authority,"verified authority and amount match original provider request");
                return Task.FromResult(new ZarinpalVerifyResult(ZarinpalVerifyState.Verified,100,5554321,amount));
            },null,ZarinpalMode.ZibalLive);
            var access=new FixturePaymentAccess(new OfflineMerchantRegistry(version,new[]{transport}),new(true,true),env,integrity);
            var coordinator=new DormantLivePaymentCoordinator(Open,access,TimeProvider.System);
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.OrderItems SET ProductName=N'Changed fixture' WHERE OrderId={order.Id}");
            Check((await coordinator.StartAsync(user.Id,order.Number)).Outcome==CoordinatorOutcome.Conflict&&requests==0,
                "tampered sealed order cannot initiate a provider call");
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.OrderItems SET ProductName=N'Fixture' WHERE OrderId={order.Id}");
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.Products SET MinimumOrderQuantity=3 WHERE Id={product.Id}",ct);
            db.PriceTiers.Add(new PriceTier{ProductVariantId=variant.Id,MinimumQuantity=2,MaximumQuantity=5,PriceIrr=90000});await db.SaveChangesAsync();
            Check(!await ApprovedPricePolicy.MatchesAsync(db,approvedDigest,ct),"changed last-tier policy requires independent reapproval");
            Check(await FrozenOrderPayable.ReadAsync(db,order,ct,integrity)==260000,"existing frozen order is grandfathered after minimum and tail changes");
            Check((await coordinator.StartAsync(user.Id,order.Number)).Outcome==CoordinatorOutcome.AuthorityReady&&requests==1,
                "authentic sealed order obtains one offline authority");
            Check((await coordinator.ReconcileAsync(authority,ct,ZarinpalMode.ZibalLive)).Outcome==CoordinatorOutcome.Applied&&verifications==1,
                "offline provider verification seals receipt and applies exact order once");
            var paidAttempt=await db.PaymentAttempts.AsNoTracking().SingleAsync();
            Check(paidAttempt.RequestIntegrityMac is not null&&paidAttempt.ReceiptIntegrityMac is not null&&
                (await coordinator.ReceiptAsync(user.Id,order.Number))?.Verified==true,"durable request and receipt seals verify");
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.PaymentAttempts SET ReceiptIntegrityMac={new string('F',64)} WHERE Id={paidAttempt.Id}");
            Check((await coordinator.ReceiptAsync(user.Id,order.Number))?.Verified==false&&
                (await coordinator.ReconcileAsync(authority,ct,ZarinpalMode.ZibalLive)).Outcome==CoordinatorOutcome.Review&&verifications==1,
                "forged durable provider receipt is never represented as verified or re-applied");
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.PaymentAttempts SET ReceiptIntegrityMac={paidAttempt.ReceiptIntegrityMac} WHERE Id={paidAttempt.Id}");
            await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE dbo.Products SET MinimumOrderQuantity=1 WHERE Id={product.Id}",ct);
            await db.GetService<IMigrator>().MigrateAsync("20270101140000_AddPaymentReceiptIntegrity");
            var blockedDowngrade=false;
            try{await db.GetService<IMigrator>().MigrateAsync("20270101130000_AddZibalPaymentMode");}catch(Microsoft.Data.SqlClient.SqlException){blockedDowngrade=true;}
            Check(blockedDowngrade&&(await db.Database.GetAppliedMigrationsAsync()).Count()==23,"authenticated provider evidence prevents downgrade");
            await db.Database.MigrateAsync();
            // The real pilot is separately approved and hidden from public
            // discovery. Test its exact 1,000 Toman / 3-unit inventory here.
            var role=new AdminRole{Name="Administrator",NormalizedName="ADMINISTRATOR"};
            db.Roles.Add(role);await db.SaveChangesAsync();
            db.UserRoles.Add(new Microsoft.AspNetCore.Identity.IdentityUserRole<long>{UserId=admin.Id,RoleId=role.Id});
            await db.SaveChangesAsync();
            var pilot=await PaymentPilotSeeder.PrepareAsync(db,env,user.Id,admin.Id,category.Id,ct);
            var pilotSettings=new Dictionary<string,string?>
            {
                ["Payments:Pilot:CustomerId"]=pilot.CustomerId.ToString(),
                ["Payments:Pilot:VariantId"]=pilot.VariantId.ToString(),
                ["Payments:Pilot:ProductSlug"]=pilot.ProductSlug,
                ["Payments:Pilot:DeliveryMethodId"]=pilot.DeliveryMethodId.ToString()
            };
            using var pilotRuntime=PaymentRuntime.Read(new ConfigurationBuilder().AddInMemoryCollection(pilotSettings).Build(),env);
            var pilotSession=new CartSession(protection,env);
            var accessor=new HttpContextAccessor{HttpContext=Context(services:otherServices)};
            var catalog=new EfCatalog(db,pilotRuntime,accessor,pilotSession);
            Check(await catalog.FindAsync(pilot.ProductSlug,ct) is null&&
                !(await catalog.SearchPageAsync(query:"محصول آزمایشی پرداخت خاتون",cancellationToken:ct)).Items.Any(),
                "pilot test SKU hidden from public and foreign customer");
            var pilotCart=new CartService(db,pilotSession,new InventoryService(db),new PricingService(),pilotRuntime);
            Check(!(await pilotCart.ChangeAsync(Context(services:otherServices),CartChange.Add,pilot.VariantId,1,ct,pilot.ProductSlug)).Succeeded,
                "another authenticated customer cannot directly add pilot SKU");
            accessor.HttpContext=Context();
            Check((await catalog.FindAsync(pilot.ProductSlug,ct))?.Irr==PaymentPilot.UnitIrr,"owner can open private exact-price SKU");
            Check(!(await pilotCart.ChangeAsync(Context(),CartChange.Add,pilot.VariantId,4,ct,pilot.ProductSlug)).Succeeded,
                "four units blocked at cart server boundary");
            Check((await pilotCart.ChangeAsync(Context(),CartChange.Add,pilot.VariantId,3,ct,pilot.ProductSlug)).Succeeded,
                "three approved units accepted");
            var pilotView=await pilotCart.ReadAsync(Context(),ct);
            Check(pilot.AllowsCart(user.Id,pilotView)&&!pilot.AllowsCart(other.Id,pilotView)&&pilotView.Amounts?.TotalIrr==30000,
                "owner, exact pilot SKU, quantity and integer price bound");
            var pilotCookieContext=Context();new CartPriceReview(protection,env).Observe(pilotCookieContext,pilotView);
            var pilotCookie=pilotCookieContext.Response.Headers.SetCookie.Single()!.Split(';')[0];
            string pilotDigest;
            await using(var policyTx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable,ct))
            {
                pilotDigest=(await ApprovedPricePolicy.CaptureAsync(db,ct)).Digest;await policyTx.CommitAsync(ct);
            }
            db.ChangeTracker.Clear();
            var foundation=new DeliveryCheckoutFoundation(db,pilotCart,pilotSession,new CartPriceReview(protection,env),
                new DeliveryCheckoutToken(protection),new OrderSettingsService(db),new DeliveryQuoteService(db),new DeliveryMethodService(db),
                new InventoryService(db),c=>ReferenceEquals(c,db)&&PaymentPilotSeeder.AllowedContext(c,env),
                (c,cancel)=>ApprovedPricePolicy.MatchesAsync(c,pilotDigest,cancel),integrity,pilot.AllowsCart,pilot.AllowsQuote);
            var pilotQuote=await foundation.PreviewAsync(Context(pilotCookie),address.Id,pilot.DeliveryMethodId,ct);
            Check(pilotQuote.Quote is DeliveryPayableQuote{PayableIrr:30000,FeeIrr:0}&&pilotQuote.Token is not null,
                "pilot preview exact amount with test pickup and protected policy");
            var pilotOrder=await foundation.PlaceAsync(Context(pilotCookie),pilotQuote.Token,ct);
            Check(pilotOrder.Outcome==OrderOutcome.Saved&&
                (await db.InventoryBalances.AsNoTracking().SingleAsync(b=>b.ProductVariantId==pilot.VariantId)).ReservedQuantity==3,
                "pilot reservation holds all three units transactionally");
            Check(await coordinator.CancelOwnedAsync(user.Id,pilotOrder.Number)&&
                (await db.InventoryBalances.AsNoTracking().SingleAsync(b=>b.ProductVariantId==pilot.VariantId)).ReservedQuantity==0,
                "pilot cancel releases all three units without payment or physical deduction");
            await db.Database.ExecuteSqlRawAsync("DBCC CHECKDB WITH NO_INFOMSGS");
        }
        finally{await db.Database.EnsureDeletedAsync();}
    }
}
