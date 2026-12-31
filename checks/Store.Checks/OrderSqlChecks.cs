using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Store.Data;
using Store.Services;
using System.Text.Json;

internal static class OrderSqlChecks
{
    internal static async Task RunAsync(string mode)
    {
        if(Environment.GetEnvironmentVariable("KHATOON_INTEGRATION_TEST")!="disposable-ci")throw new InvalidOperationException("Disposable CI only");
        var cs=new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ConnectionStrings__KhatoonEquipmentDb")??"");
        if(cs.InitialCatalog!="KhatoonDisposableCi"||!cs.DataSource.StartsWith("127.0.0.1,",StringComparison.Ordinal))throw new InvalidOperationException("Refuse non-disposable database");
        await using var db=new KhatoonDbContext(new DbContextOptionsBuilder<KhatoonDbContext>().UseSqlServer(cs.ConnectionString).Options);
        const string sku="CI-C-NEW";
        var variant=await db.ProductVariants.SingleAsync(v=>v.Sku==sku);
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"Orders:EnableRehearsal","true"}}).Build();
        var env=new TestEnvironment();
        var policy=new OrderRehearsalPolicy(db,config,env);
        var inventory=new InventoryService(db);
        var settings=new OrderSettingsService(db);
        var life=new OrderLifecycleService(db,settings,policy,inventory);
        if(mode=="prepare")
        {
            if(!policy.Enabled)throw new InvalidOperationException("Rehearsal gate disabled");
            env.EnvironmentName="Production";if(policy.Enabled)throw new InvalidOperationException("Production order gate bypass");env.EnvironmentName="Development";
            var mainCs=new SqlConnectionStringBuilder(cs.ConnectionString){InitialCatalog="KhatoonEquipmentDb"};
            await using var main=new KhatoonDbContext(new DbContextOptionsBuilder<KhatoonDbContext>().UseSqlServer(mainCs.ConnectionString).Options);
            if(new OrderRehearsalPolicy(main,config,env).Enabled)throw new InvalidOperationException("Original database gate bypass");
            var balance=await db.InventoryBalances.SingleAsync(b=>b.ProductVariantId==variant.Id);
            if(balance.OnHandQuantity!=5||balance.ReservedQuantity!=0)throw new InvalidOperationException("Unexpected synthetic SKU stock");
            var w=new Warehouse{Name="Order CI warehouse",Code="ORDER-CI"};db.Warehouses.Add(w);
            balance.OnHandQuantity=2;
            db.InventoryBalances.Add(new InventoryBalance{ProductVariantId=variant.Id,Warehouse=w,OnHandQuantity=3});
            await db.SaveChangesAsync();
            Console.WriteLine("PASS: original/production gates closed and two synthetic warehouses prepared");
        }
        else if(mode=="state")
        {
            var balances=await db.InventoryBalances.AsNoTracking().Where(b=>b.ProductVariantId==variant.Id).OrderBy(b=>b.WarehouseId)
                .Select(b=>new{physical=b.OnHandQuantity,reserved=b.ReservedQuantity}).ToListAsync();
            var orders=await db.Orders.AsNoTracking().OrderBy(o=>o.Id).Select(o=>new{id=o.Id,number=o.Number,status=(byte)o.Status,total=o.TotalIrr,created=o.CreatedUtc,expires=o.ExpiresUtc,customer=o.CustomerId}).ToListAsync();
            var reservations=await db.OrderReservations.AsNoTracking().OrderBy(r=>r.OrderId).ThenBy(r=>r.WarehouseId).Select(r=>new{orderId=r.OrderId,quantity=r.Quantity,status=(byte)r.Status}).ToListAsync();
            var sales=await db.InventoryTransactions.CountAsync(t=>t.ProductVariantId==variant.Id&&t.TransactionType=="OrderSale");
            var history=await db.OrderStatusHistory.AsNoTracking().OrderBy(h=>h.Id)
                .Select(h=>new{orderId=h.OrderId,from=h.FromStatus,to=h.ToStatus,actor=h.Actor,actorId=h.ActorId,actorLabel=h.ActorLabel,reason=h.Reason}).ToListAsync();
            Console.WriteLine("ORDER-STATE:"+JsonSerializer.Serialize(new{balances,orders,reservations,sales,history}));
        }
        else if(mode=="expire")
        {
            var order=await db.Orders.SingleAsync(o=>o.Status==OrderStatus.Reserved);
            order.CreatedUtc=DateTime.UtcNow.AddMinutes(-60);order.ExpiresUtc=DateTime.UtcNow.AddSeconds(-1);
            await db.SaveChangesAsync();
        }
        else if(mode=="pay")
        {
            var order=await db.Orders.AsNoTracking().SingleAsync(o=>o.Status==OrderStatus.Reserved);
            var amount=order.TotalIrr;var number=order.Number;var reference="CI-VERIFIED-"+Guid.NewGuid().ToString("N");
            var before=await db.InventoryBalances.AsNoTracking().Where(b=>b.ProductVariantId==variant.Id).SumAsync(b=>b.OnHandQuantity);
            var reserved=await db.InventoryBalances.AsNoTracking().Where(b=>b.ProductVariantId==variant.Id).SumAsync(b=>b.ReservedQuantity);
            if(reserved!=2)throw new InvalidOperationException("Expected 2 reserved items");
            var wrong=await life.CompleteVerifiedRehearsalPaymentAsync(number,amount+1,reference,default);
            if(wrong.Outcome!=OrderOutcome.Conflict)throw new InvalidOperationException("Wrong verified amount accepted");
            db.ChangeTracker.Clear();
            if((await life.CompleteVerifiedRehearsalPaymentAsync(number,amount,reference,default)).Outcome!=OrderOutcome.Saved)throw new InvalidOperationException("Deduction failed");
            db.ChangeTracker.Clear();
            if((await life.CompleteVerifiedRehearsalPaymentAsync(number,amount,reference,default)).Outcome!=OrderOutcome.Saved)throw new InvalidOperationException("Duplicate receipt failed");
            db.ChangeTracker.Clear();
            var after=await db.InventoryBalances.AsNoTracking().Where(b=>b.ProductVariantId==variant.Id).SumAsync(b=>b.OnHandQuantity);
            var holds=await db.InventoryBalances.AsNoTracking().Where(b=>b.ProductVariantId==variant.Id).SumAsync(b=>b.ReservedQuantity);
            if(after!=before-2||holds!=0)throw new InvalidOperationException("Incorrect deduction/release");
            if(await db.InventoryTransactions.Where(t=>t.TransactionType=="OrderSale"&&t.Reference=="008D|"+number).SumAsync(t=>t.QuantityDelta)!=-2)throw new InvalidOperationException("Missing or repeated sale ledger");
            Console.WriteLine("PASS: exact verified test amount, one physical deduction, release and idempotent internal receipt (no payment provider)");
        }
        else if(mode=="customer-history")
        {
            var order=await db.Orders.AsNoTracking().FirstAsync(o=>o.IsRehearsal);
            var service=new CustomerOrderService(db,policy,settings);
            var own=await service.ReadAsync(order.CustomerId,order.Number,default);
            if(own is null||own.History.Count!=2)throw new InvalidOperationException("Rehearsal owner history unavailable");
            if(await service.ReadAsync(-1,order.Number,default) is not null)throw new InvalidOperationException("Invalid owner read");
            env.EnvironmentName="Production";
            if(await service.ReadAsync(order.CustomerId,order.Number,default) is not null||(await service.ListAsync(order.CustomerId,null,1,default))?.Total!=0)
                throw new InvalidOperationException("Rehearsal history visible in production");
            Console.WriteLine("PASS: named rehearsal history reads allowed, production and foreign owners excluded");
        }
        else if(mode=="history")
        {
            var orders=await db.Orders.AsNoTracking().ToListAsync();
            var history=await db.OrderStatusHistory.AsNoTracking().OrderBy(h=>h.Id).ToListAsync();
            foreach(var order in orders)
            {
                var events=history.Where(h=>h.OrderId==order.Id).ToList();
                if(events.Count!=(order.Status==OrderStatus.Reserved?1:2)||events[0].FromStatus is not null||events[0].ToStatus!=OrderStatus.Reserved
                    ||events[0].Actor!=OrderHistoryActor.Customer||events[^1].ToStatus!=order.Status)
                    throw new InvalidOperationException("Order history does not match actual lifecycle");
                if(events.Count==2&&events[1].FromStatus!=OrderStatus.Reserved)throw new InvalidOperationException("Missing actual previous status");
            }
            var eventRow=await db.OrderStatusHistory.FirstAsync();
            var rejected=false;eventRow.Reason="tamper CI history";
            try{await db.SaveChangesAsync();}catch(InvalidOperationException e)when(e.Message.Contains("تاریخچه سفارش")){rejected=true;}
            if(!rejected)throw new InvalidOperationException("History modification accepted");
            db.ChangeTracker.Clear();rejected=false;db.OrderStatusHistory.Remove(await db.OrderStatusHistory.FirstAsync());
            try{await db.SaveChangesAsync();}catch(InvalidOperationException e)when(e.Message.Contains("تاریخچه سفارش")){rejected=true;}
            if(!rejected)throw new InvalidOperationException("History deletion accepted");
            db.ChangeTracker.Clear();
            if(await db.OrderStatusHistory.CountAsync()!=history.Count)throw new InvalidOperationException("History row count changed");
            try
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"INSERT dbo.OrderStatusHistory(OrderId,FromStatus,ToStatus,Actor,RecordedUtc) VALUES({orders[0].Id},NULL,4,4,SYSUTCDATETIME());");
                throw new InvalidOperationException("Invalid actor/transition accepted");
            }
            catch(SqlException e)when(e.Number==547){}
            Console.WriteLine("PASS: order audit chain, immutable history, no false actor/state or duplicate events");
        }
        else throw new InvalidOperationException("Unknown order check");
    }
    private sealed class TestEnvironment:IWebHostEnvironment
    {
        public string EnvironmentName {get;set;}="Development";
        public string ApplicationName {get;set;}="Store.Checks";
        public string ContentRootPath {get;set;}="";
        public string WebRootPath {get;set;}="";
        public IFileProvider ContentRootFileProvider {get;set;}=new NullFileProvider();
        public IFileProvider WebRootFileProvider {get;set;}=new NullFileProvider();
    }
}
