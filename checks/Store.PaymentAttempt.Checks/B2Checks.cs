using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Store.Data;
using Store.Services;
using Store.Services.Payments;

internal static class B2Checks
{
    private static void Check(bool truth,string label)
    {
        if(!truth)throw new Exception("FAIL B2: "+label);
        Console.WriteLine("PASS B2: "+label);
    }

    private sealed class TestEnvironment:IWebHostEnvironment
    {
        public string EnvironmentName {get;set;}=Environments.Development;
        public string ApplicationName {get;set;}="Store.PaymentAttempt.Checks";
        public string WebRootPath {get;set;}="";
        public IFileProvider WebRootFileProvider {get;set;}=new NullFileProvider();
        public string ContentRootPath {get;set;}="";
        public IFileProvider ContentRootFileProvider {get;set;}=new NullFileProvider();
    }

    private sealed class ManualTime(DateTimeOffset now):TimeProvider
    {
        private DateTimeOffset value=now;
        public override DateTimeOffset GetUtcNow()=>value;
        public void Advance(TimeSpan span)=>value=value.Add(span);
    }

    internal static async Task RunAsync()
    {
        var name="KhatoonEquipmentDb_Upgrade_00000000_000000_"+Guid.NewGuid().ToString("N")[..8];
        var options=new DbContextOptionsBuilder<KhatoonDbContext>()
            .UseSqlServer($"Server=(localdb)\\MSSQLLocalDB;Database={name};Integrated Security=True;TrustServerCertificate=True").Options;
        KhatoonDbContext Open()=>new(options);
        await using var db=Open();
        if(await db.Database.CanConnectAsync())throw new InvalidOperationException("Disposable database unexpectedly already exists.");
        try
        {
            await db.Database.MigrateAsync();
            Check(!db.Database.HasPendingModelChanges(),"snapshot agrees with runtime");
            var time=new ManualTime(DateTimeOffset.UtcNow);
            var now=time.GetUtcNow().UtcDateTime;
            var customer=new Customer {Phone="+989120000009"};
            var product=new Product {PersianName="fixture",Slug="b2-fixture",IsPublished=true};
            var warehouse=new Warehouse {Name="fixture",Code="B2"};
            db.AddRange(customer,product,warehouse);await db.SaveChangesAsync();
            var cart=new Cart {CustomerId=customer.Id,Status=CartStatus.Active};
            var variant=new ProductVariant {ProductId=product.Id,Sku="B2",RetailPriceIrr=100000};
            db.AddRange(cart,variant);await db.SaveChangesAsync();
            Order Fixture()=>new()
            {
                CustomerId=customer.Id,CartId=cart.Id,OperationId=Guid.NewGuid(),
                Number="KH-"+Guid.NewGuid().ToString("N").ToUpperInvariant(),
                Status=OrderStatus.Reserved,IsRehearsal=true,SourceAddressId=1,AddressTitle="fixture",
                RecipientName="fixture",RecipientPhone=customer.Phone,Province="fixture",City="fixture",AddressLine="fixture",
                PostalCode="1234567890",RetailIrr=200000,TotalIrr=200000,
                CreatedUtc=now.AddMinutes(-60),ModifiedUtc=now,ExpiresUtc=now.AddMinutes(30),
                Items={new OrderItem {ProductVariantId=variant.Id,ProductName="fixture",ProductSlug=product.Slug,
                    Sku=variant.Sku,VariantLabel="fixture",Quantity=2,RetailUnitIrr=100000,UnitIrr=100000,TotalIrr=200000}}
            };
            var orders=Enumerable.Range(0,12).Select(_=>Fixture()).ToArray();
            db.Orders.AddRange(orders);await db.SaveChangesAsync();
            db.InventoryBalances.Add(new InventoryBalance {ProductVariantId=variant.Id,WarehouseId=warehouse.Id,OnHandQuantity=40,ReservedQuantity=24});
            await db.SaveChangesAsync();
            foreach(var o in orders)db.OrderReservations.Add(new OrderReservation {OrderId=o.Id,ProductVariantId=variant.Id,
                WarehouseId=warehouse.Id,Quantity=2,Status=OrderReservationStatus.Held,CreatedUtc=now});
            await db.SaveChangesAsync();

            var merchantVersion=Guid.NewGuid();
            int requestCalls=0,verifyCalls=0,timeoutCalls=0,raceCalls=0;
            var requestEntered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var requestRelease=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var verifyEntered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var verifyRelease=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var oldEntered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var oldRelease=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var newEntered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var newRelease=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            string Authority(int i)=>"S"+new string((char)('a'+i),35);
            int OrderIndex(string number)=>Array.FindIndex(orders,o=>o.Number==number);
            int AuthorityIndex(string? authority)=>authority is null?-1:authority[1]-'a';
            async Task<ZarinpalRequestResult> Request(long amount,string number,CancellationToken ct)
            {
                Interlocked.Increment(ref requestCalls);
                var index=OrderIndex(number);
                await using var seen=Open();
                var persisted=await seen.PaymentAttempts.SingleAsync(p=>p.OrderId==orders[index].Id,ct);
                Check(persisted.State==PaymentAttemptState.Requesting&&persisted.LeaseToken is not null&&
                    persisted.MerchantVersion==merchantVersion&&persisted.AmountIrr==amount,"request claim committed before transport I/O");
                if(index==0){requestEntered.TrySetResult();await requestRelease.Task.WaitAsync(ct);}
                if(index==1)throw new HttpRequestException("synthetic timeout");
                return new(ZarinpalRequestState.ReadyToRedirect,100,Authority(index));
            }
            async Task<ZarinpalVerifyResult> Verify(long amount,string? authority,CancellationToken ct)
            {
                Interlocked.Increment(ref verifyCalls);
                var index=AuthorityIndex(authority);
                await using var seen=Open();
                var persisted=await seen.PaymentAttempts.SingleAsync(p=>p.OrderId==orders[index].Id,ct);
                Check(persisted.State==PaymentAttemptState.Verifying&&persisted.LeaseToken is not null&&
                    persisted.AmountIrr==amount&&persisted.Authority==authority,"verify claim and exact evidence persisted before transport I/O");
                if(index==0){verifyEntered.TrySetResult();await verifyRelease.Task.WaitAsync(ct);}
                if(index==9&&Interlocked.Increment(ref timeoutCalls)==1)throw new HttpRequestException("synthetic verify timeout");
                if(index==10)time.Advance(TimeSpan.FromMinutes(3));
                if(index==11)
                {
                    if(Interlocked.Increment(ref raceCalls)==1)
                    {oldEntered.TrySetResult();await oldRelease.Task.WaitAsync(ct);}
                    else
                    {newEntered.TrySetResult();await newRelease.Task.WaitAsync(ct);}
                }
                return index switch
                {
                    2=>new(ZarinpalVerifyState.AlreadyVerified,101),
                    3=>new(ZarinpalVerifyState.Verified,100,993,1),
                    4=>new(ZarinpalVerifyState.Verified,100,990,amount), // collision with already applied receipt
                    8=>new(ZarinpalVerifyState.Indeterminate,100), // adapter rejected positive response echo
                    _=>new(ZarinpalVerifyState.Verified,100,990+index,amount)
                };
            }
            var coordinator=new RehearsalPaymentCoordinator(Open,new OfflinePaymentTransport(merchantVersion,Request,Verify),time);
            async Task<CoordinatorResult> Start(int i)=>await coordinator.RequestAsync(customer.Id,orders[i].Id,Guid.NewGuid());
            async Task<CoordinatorResult> Finish(int i)=>await coordinator.VerifyAsync(customer.Id,orders[i].Id,Authority(i));
            async Task<bool> Blocked(int i)
            {
                await using var read=Open();
                return await OrderLifecycleService.BlockingAttempts(read).AnyAsync(p=>p.OrderId==orders[i].Id);
            }
            OrderLifecycleService Lifecycle(KhatoonDbContext context)=>new(context,new OrderSettingsService(context),
                new OrderRehearsalPolicy(context,new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
                    {["Orders:EnableRehearsal"]="true"}).Build(),new TestEnvironment()),new InventoryService(context));
            async Task CheckCancelBlocked(int i)
            {
                await using var read=Open();
                Check((await Lifecycle(read).CancelAsync(customer.Id,orders[i].Number,CancellationToken.None)).Outcome==OrderOutcome.Conflict,
                    "actual lifecycle cancellation blocked during pending payment");
            }
            async Task<PaymentAttempt> Read(int i)
            {
                await using var read=Open();
                return await read.PaymentAttempts.AsNoTracking().SingleAsync(p=>p.OrderId==orders[i].Id);
            }
            async Task CheckStock(long onHand,long reserved,string label)
            {
                await using var read=Open();var balance=await read.InventoryBalances.SingleAsync(x=>x.ProductVariantId==variant.Id);
                Check(balance.OnHandQuantity==onHand&&balance.ReservedQuantity==reserved,label);
            }
            Check((await coordinator.RequestAsync(customer.Id+1,orders[0].Id,Guid.NewGuid())).Outcome==CoordinatorOutcome.NotFound&&requestCalls==0,"wrong owner cannot request");
            var first=Start(0);await requestEntered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Check((await Start(0)).Outcome==CoordinatorOutcome.Busy&&requestCalls==1,"concurrent request replay cannot duplicate I/O");
            Check(await Blocked(0),"request in flight blocks cancel and expiry guard");
            await CheckCancelBlocked(0);
            requestRelease.TrySetResult();
            Check((await first).Outcome==CoordinatorOutcome.AuthorityReady,"request result durable");
            Check((await Start(0)).Outcome==CoordinatorOutcome.AuthorityReady&&requestCalls==1,"authority replay uses existing attempt");
            Check((await coordinator.VerifyAsync(customer.Id+1,orders[0].Id,Authority(0))).Outcome==CoordinatorOutcome.NotFound&&verifyCalls==0,"wrong owner cannot verify");
            Check((await coordinator.VerifyAsync(customer.Id,orders[0].Id,Authority(7))).Outcome==CoordinatorOutcome.NotFound&&verifyCalls==0,"wrong authority cannot verify");
            var paying=Finish(0);await verifyEntered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Check((await Finish(0)).Outcome==CoordinatorOutcome.Busy&&verifyCalls==1,"concurrent verify cannot duplicate I/O");
            Check(await Blocked(0),"verifying blocks cancel and expiry guard");
            await CheckCancelBlocked(0);
            verifyRelease.TrySetResult();
            Check((await paying).Outcome==CoordinatorOutcome.Applied,"receipt applied to rehearsal order");
            Check((await Finish(0)).Outcome==CoordinatorOutcome.Applied&&verifyCalls==1,"receipt replay no I/O or repeat deduction");
            await CheckStock(38,22,"physical and reserved inventory deducted once");
            await using(var read=Open())
            {
                var order=await read.Orders.SingleAsync(o=>o.Id==orders[0].Id);
                Check(order.Status==OrderStatus.Paid&&order.PaymentReference=="ZP-SANDBOX|990","order receipt recorded");
                Check(await read.OrderReservations.AnyAsync(r=>r.OrderId==order.Id&&r.Status==OrderReservationStatus.Consumed),"reservation consumed");
                Check(await read.InventoryTransactions.CountAsync(t=>t.ProductVariantId==variant.Id&&t.TransactionType=="OrderSale")==1 &&
                    await read.OrderStatusHistory.CountAsync(h=>h.OrderId==order.Id&&h.ToStatus==OrderStatus.Paid)==1,"one inventory movement and one paid history");
            }
            Check((await Start(1)).Outcome==CoordinatorOutcome.Review&&
                (await Read(1)).ReviewReason==PaymentReviewReason.RequestUncertain,"uncertain request durable review");
            int prior=requestCalls;Check((await Start(1)).Outcome==CoordinatorOutcome.Review&&requestCalls==prior,"uncertain request not blindly retried");
            Check(await Blocked(1),"uncertain request holds stock for reconciliation");
            Check((await Start(2)).Outcome==CoordinatorOutcome.AuthorityReady,"101 fixture authority ready");
            Check((await Finish(2)).Outcome==CoordinatorOutcome.Review&&(await Read(2)).ReviewReason==PaymentReviewReason.AlreadyVerified,"101 never paid");
            int before=verifyCalls;Check((await Finish(2)).Outcome==CoordinatorOutcome.Review&&verifyCalls==before,"101 never automatically retried");
            Check((await Start(3)).Outcome==CoordinatorOutcome.AuthorityReady,"amount mismatch fixture authority ready");
            Check((await Finish(3)).Outcome==CoordinatorOutcome.Review&&(await Read(3)).ReviewReason==PaymentReviewReason.InvalidProviderEvidence,"amount mismatch durable review");
            Check((await Start(4)).Outcome==CoordinatorOutcome.AuthorityReady,"duplicate reference fixture authority ready");
            Check((await Finish(4)).Outcome==CoordinatorOutcome.Review&&(await Read(4)).ReviewReason==PaymentReviewReason.DuplicateReference,"duplicate reference durable review");
            Check((await Start(5)).Outcome==CoordinatorOutcome.AuthorityReady,"merchant rotation fixture authority ready");
            var rotated=new RehearsalPaymentCoordinator(Open,new OfflinePaymentTransport(Guid.NewGuid(),Request,Verify),time);
            before=verifyCalls;Check((await rotated.VerifyAsync(customer.Id,orders[5].Id,Authority(5))).Outcome==CoordinatorOutcome.Review&&verifyCalls==before&&
                (await Read(5)).ReviewReason==PaymentReviewReason.MerchantBinding,"changed merchant configuration never verifies old attempt");
            Check((await Start(8)).Outcome==CoordinatorOutcome.AuthorityReady,"malformed positive evidence fixture authority ready");
            Check((await Finish(8)).Outcome==CoordinatorOutcome.Review&&
                (await Read(8)).ReviewReason==PaymentReviewReason.InvalidProviderEvidence,
                "adapter-shaped malformed positive response requires review");
            Check((await Start(9)).Outcome==CoordinatorOutcome.AuthorityReady,"verify timeout fixture authority ready");
            Check((await Finish(9)).Outcome==CoordinatorOutcome.Busy&&(await Read(9)).State==PaymentAttemptState.VerifyUnknown,
                "verify timeout remains uncertain without releasing stock");
            Check(await Blocked(9),"verify timeout blocks reservation release");
            Check((await Finish(9)).Outcome==CoordinatorOutcome.Applied&&timeoutCalls==2,
                "verify retry uses same stored authority, then applies exact receipt once");
            await CheckStock(36,20,"second receipt deducted exactly once after verify retry");
            Check((await Start(10)).Outcome==CoordinatorOutcome.AuthorityReady,"stale positive reply fixture authority ready");
            Check((await Finish(10)).Outcome==CoordinatorOutcome.Review&&
                (await Read(10)).ReviewReason==PaymentReviewReason.StaleProviderEvidence,
                "positive provider reply after expired lease quarantined rather than consumed");
            Check((await Start(11)).Outcome==CoordinatorOutcome.AuthorityReady,"stale worker race fixture authority ready");
            var oldWorker=Finish(11);
            await oldEntered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            time.Advance(TimeSpan.FromMinutes(3));
            var newWorker=Finish(11);
            await newEntered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            var successor=(await Read(11)).LeaseToken;
            time.Advance(TimeSpan.FromMinutes(3));
            oldRelease.TrySetResult();
            Check((await oldWorker).Outcome==CoordinatorOutcome.Busy&&
                (await Read(11)).LeaseToken==successor&&
                (await Read(11)).State==PaymentAttemptState.Verifying,
                "old worker cannot recover or quarantine successor's expired lease");
            newRelease.TrySetResult();
            Check((await newWorker).Outcome==CoordinatorOutcome.Review&&
                (await Read(11)).ReviewReason==PaymentReviewReason.StaleProviderEvidence,
                "successor owns expiry recovery and quarantines its stale receipt");
            Check((await Start(6)).Outcome==CoordinatorOutcome.AuthorityReady,"invalid reservation fixture authority ready");
            await using(var damaged=Open())
            {
                var r=await damaged.OrderReservations.SingleAsync(x=>x.OrderId==orders[6].Id);
                r.Status=OrderReservationStatus.Released;r.CompletedUtc=now;
                var balance=await damaged.InventoryBalances.SingleAsync(x=>x.ProductVariantId==variant.Id);
                balance.ReservedQuantity-=2;await damaged.SaveChangesAsync();
            }
            Check((await Finish(6)).Outcome==CoordinatorOutcome.Review&&(await Read(6)).ReviewReason==PaymentReviewReason.InvalidReservation,"released reservation cannot consume stock");
            Check((await Start(7)).Outcome==CoordinatorOutcome.AuthorityReady,"late payment fixture authority ready");
            await using(var expired=Open())
            {
                var o=await expired.Orders.SingleAsync(x=>x.Id==orders[7].Id);
                o.ExpiresUtc=DateTime.UtcNow.AddSeconds(-1);
                await expired.SaveChangesAsync();
            }
            await using(var expiryContext=Open())
            {
                Check(await Lifecycle(expiryContext).ExpireDueAsync(CancellationToken.None)==0 &&
                    (await expiryContext.Orders.AsNoTracking().SingleAsync(o=>o.Id==orders[7].Id)).Status==OrderStatus.Reserved,
                    "actual expiry worker skips expired order with pending payment");
            }
            time.Advance(TimeSpan.FromMinutes(31));
            Check((await Finish(7)).Outcome==CoordinatorOutcome.Review&&(await Read(7)).ReviewReason==PaymentReviewReason.LateOrInactiveOrder,"late receipt durable review, never paid");
            await CheckStock(36,18,"no other receipt deducted inventory");
            await using(var read=Open())
            {
                Check(await read.Orders.CountAsync(o=>o.Status==OrderStatus.Paid)==2&&await read.PaymentAttempts.CountAsync(p=>p.ApplicationOutcome==PaymentApplicationOutcome.ManualReview)==10,"two paid orders and ten review attempts");
                Check(await read.InventoryTransactions.CountAsync(t=>t.TransactionType=="OrderSale")==2,"no duplicate movements on late or mismatched evidence");
            }
            await db.Database.ExecuteSqlRawAsync("DBCC CHECKDB WITH NO_INFOMSGS");
            Console.WriteLine("All 011-B2 offline coordinator checks passed.");
        }
        finally {await db.Database.EnsureDeletedAsync();}
    }
}
