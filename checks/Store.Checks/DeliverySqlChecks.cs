using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;
using Store.Services;

internal static class DeliverySqlChecks
{
    static void Check(bool value,string label)
    {
        if(!value)throw new InvalidOperationException(label);
        Console.WriteLine("PASS: "+label);
    }
    public static void Rules()
    {
        Check(DeliveryRules.DestinationPart(" كرمان ")?.Key==DeliveryRules.DestinationPart("کرمان")?.Key,"delivery Persian/Arabic location normalization");
        Check(DeliveryRules.DestinationPart("اسلام‌شهر")?.Key==DeliveryRules.DestinationPart("اسلام شهر")?.Key,"delivery location spacing normalization");
        Check(DeliveryRules.DestinationPart("نامشخص") is null&&DeliveryRules.DestinationPart("unknown") is null,"no unknown destination wildcard");
        Check(DeliveryRules.ParseCoverage("کرمان\nكرمان | کرمان") is null&&DeliveryRules.ParseCoverage("کرمان |") is null,"overlapping coverage and incomplete city rejected");
        Check(DeliveryRules.TryToman("۲۵۰۰۰",out var irr)&&irr==250000,"delivery fee exact تومان to ریال");
        Check(DeliveryRules.TryToman("0",out irr)&&irr==0&&!DeliveryRules.ValidFee(DeliveryMethodKind.FixedFee,0,false),"zero fee requires explicit confirmation");
        Check(!DeliveryRules.ValidFee(DeliveryMethodKind.Pickup,null,true)&&!DeliveryRules.ValidFee(DeliveryMethodKind.ManualQuote,0,false),"pickup must have real zero fee; manual quote never zero/payable");
        Check(!DeliveryRules.TryToman("922337203685477581",out _),"delivery fee overflow rejected");
    }
    public static async Task RunAsync()
    {
        if(Environment.GetEnvironmentVariable("KHATOON_INTEGRATION_TEST")!="disposable-ci")throw new InvalidOperationException("Disposable CI only");
        var cs=new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ConnectionStrings__KhatoonEquipmentDb")??"");
        if(cs.InitialCatalog!="KhatoonDisposableCi"||!cs.DataSource.StartsWith("127.0.0.1,",StringComparison.Ordinal))throw new InvalidOperationException("Refuse non-disposable database");
        await using var db=new KhatoonDbContext(new DbContextOptionsBuilder<KhatoonDbContext>().UseSqlServer(cs.ConnectionString).Options);
        const string ownerPhone="+989120000087",foreignPhone="+989120000088",label="CI owned delivery resolver";
        if(await db.Customers.AnyAsync(x=>x.Phone==ownerPhone||x.Phone==foreignPhone)||await db.DeliveryMethods.AnyAsync(x=>x.Name==label))
            throw new InvalidOperationException("Delivery fixture already exists");
        var beforeOrders=await db.Orders.CountAsync();var beforeAttempts=await db.PaymentAttempts.CountAsync();var beforeReservations=await db.OrderReservations.CountAsync();
        var adminId=await db.Users.Select(u=>u.Id).OrderBy(id=>id).FirstAsync();
        var me=new Customer{Phone=ownerPhone};var other=new Customer{Phone=foreignPhone};
        db.Customers.AddRange(me,other);await db.SaveChangesAsync();
        CustomerAddress Address(long id,string province,string city,string title)=>new()
        {CustomerId=id,Title=title,RecipientName="CI fixture",RecipientPhone=ownerPhone,Province=province,City=city,
            AddressLine="Disposable fixture only",PostalCode="0123456789",CreatedUtc=DateTime.UtcNow,ModifiedUtc=DateTime.UtcNow};
        var own=Address(me.Id,"کرمان","کرمان","Owned");
        var outside=Address(me.Id,"تهران","تهران","Outside");
        var unknown=Address(me.Id,"نامشخص","کرمان","Unknown");
        var foreign=Address(other.Id,"کرمان","کرمان","Foreign");
        db.CustomerAddresses.AddRange(own,outside,unknown,foreign);await db.SaveChangesAsync();
        var service=new DeliveryMethodService(db);var resolver=new DeliveryQuoteService(db);var ct=CancellationToken.None;
        try
        {
            var input=new DeliveryMethodInput{Name=label,Kind=DeliveryMethodKind.FixedFee,FeeToman="۲۰۰۰۰",IsEnabled=true,CoverageText="كرمان | كرمان"};
            Check((await service.SaveAsync(input,adminId,ct)).Outcome==DeliverySaveOutcome.Saved,"real delivery method configured in disposable SQL");
            var method=(await service.ListAsync(ct)).Single(x=>x.Name==label);
            var result=await resolver.ResolveOwnedAddressAsync(me.Id,own.Id,method.Id,3_000_000,ct);
            Check(result is DeliveryPayableQuote q&&q.FeeIrr==200_000&&q.PayableIrr==3_200_000&&q.Identity.GoodsIrr==3_000_000&&q.Identity.AddressId==own.Id&&q.Identity.AddressRevision==Convert.ToBase64String(own.RowVersion)&&q.Identity.Revision==method.Revision&&q.Identity.ExpiresUtc>q.Identity.QuotedUtc&&q.Identity.ProvinceKey=="کرمان","owned-address quote immutable identity/revisions, exact goods plus fee, explicit lifetime");
            Check(await resolver.ResolveOwnedAddressAsync(me.Id,foreign.Id,method.Id,3_000_000,ct) is DeliveryUnavailable {Reason:DeliveryQuoteFailure.InvalidAddress},"foreign address denied");
            Check(await resolver.ResolveOwnedAddressAsync(me.Id,outside.Id,method.Id,3_000_000,ct) is DeliveryUnavailable {Reason:DeliveryQuoteFailure.OutsideCoverage},"outside configured coverage denied");
            Check(await resolver.ResolveOwnedAddressAsync(me.Id,own.Id,method.Id,long.MaxValue,ct) is DeliveryUnavailable {Reason:DeliveryQuoteFailure.AmountOverflow},"sum overflow fails closed");
            var old=DeliveryMethodService.Input(method);
            var modified=DeliveryMethodService.Input(method);modified.CoverageText="کرمان";
            Check((await service.SaveAsync(modified,adminId,ct)).Outcome==DeliverySaveOutcome.Saved,"coverage-only save");
            var changed=(await service.ReadAsync(method.Id,ct))!;
            Check(changed.Revision!=method.Revision,"coverage-only edit changes parent rowversion");
            Check((await service.SaveAsync(old,adminId,ct)).Outcome==DeliverySaveOutcome.Conflict,"stale method revision rejected");
            modified=DeliveryMethodService.Input(changed);modified.Nationwide=true;modified.CoverageText="";
            modified.Kind=DeliveryMethodKind.ManualQuote;modified.FeeToman=null;modified.ZeroFeeConfirmed=false;
            Check((await service.SaveAsync(modified,adminId,ct)).Outcome==DeliverySaveOutcome.Saved,"configure actual manual quote with no invented fee");
            Check(await resolver.ResolveOwnedAddressAsync(me.Id,own.Id,method.Id,3_000_000,ct) is DeliveryManualQuote m&&m.Identity.AddressId==own.Id,"manual eligible quote distinct from payable amount");
            Check(await resolver.ResolveOwnedAddressAsync(me.Id,unknown.Id,method.Id,3_000_000,ct) is DeliveryUnavailable {Reason:DeliveryQuoteFailure.InvalidAddress},"nationwide excludes explicitly unknown destination");
            changed=(await service.ReadAsync(method.Id,ct))!;modified=DeliveryMethodService.Input(changed);
            modified.Kind=DeliveryMethodKind.Pickup;modified.FeeToman="0";modified.ZeroFeeConfirmed=true;modified.Instructions="Disposable pickup fixture";
            Check((await service.SaveAsync(modified,adminId,ct)).Outcome==DeliverySaveOutcome.Saved,"explicit pickup zero and instructions");
            Check(await resolver.ResolveOwnedAddressAsync(me.Id,outside.Id,method.Id,3_000_000,ct) is DeliveryPayableQuote z&&z.FeeIrr==0&&z.PayableIrr==3_000_000,"explicit pickup is only known zero, not unknown manual");
            await db.Customers.Where(x=>x.Id==me.Id).ExecuteUpdateAsync(s=>s.SetProperty(x=>x.IsActive,false));
            Check(await resolver.ResolveOwnedAddressAsync(me.Id,own.Id,method.Id,3_000_000,ct) is DeliveryUnavailable {Reason:DeliveryQuoteFailure.InvalidAddress},"inactive customer cannot obtain quote");
            await db.Customers.Where(x=>x.Id==me.Id).ExecuteUpdateAsync(s=>s.SetProperty(x=>x.IsActive,true));
            changed=(await service.ReadAsync(method.Id,ct))!;modified=DeliveryMethodService.Input(changed);modified.IsEnabled=false;
            Check((await service.SaveAsync(modified,adminId,ct)).Outcome==DeliverySaveOutcome.Saved,"disable method");
            Check(await resolver.ResolveOwnedAddressAsync(me.Id,own.Id,method.Id,3_000_000,ct) is DeliveryUnavailable {Reason:DeliveryQuoteFailure.Unavailable},"disabled method never quotes");
            Check(await db.Orders.CountAsync()==beforeOrders&&await db.PaymentAttempts.CountAsync()==beforeAttempts&&await db.OrderReservations.CountAsync()==beforeReservations,"delivery config and quote resolver create no order, payment or reservation");
        }
        finally
        {
            db.ChangeTracker.Clear();
            await db.DeliveryMethods.Where(x=>x.Name==label).ExecuteDeleteAsync();
            await db.CustomerAddresses.Where(x=>x.CustomerId==me.Id||x.CustomerId==other.Id).ExecuteDeleteAsync();
            await db.Customers.Where(x=>x.Id==me.Id||x.Id==other.Id).ExecuteDeleteAsync();
        }
    }
}
