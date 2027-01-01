using Microsoft.Data.SqlClient;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services.Payments;

internal static class MerchantVersionIdentity
{
    internal static Guid DeriveZibal(string merchantId)=>new Guid(SHA256.HashData(Encoding.UTF8.GetBytes("Khatoon.Zibal.Live.Merchant.v1|"+merchantId)).AsSpan(0,16));
    internal static Guid Derive(string merchantId)
    {
        var canonical=Guid.ParseExact(merchantId,"D").ToString("D");
        var digest=SHA256.HashData(Encoding.UTF8.GetBytes("Khatoon.Zarinpal.Live.Merchant.v1|"+canonical));
        return new Guid(digest.AsSpan(0,16));
    }
}

internal interface ILivePaymentAccess
{
    PaymentIntegrity? Integrity {get;}
    bool Initiation {get;}
    bool Reconciliation {get;}
    bool Allows(KhatoonDbContext db);
    bool AllowsOrder(long customer,Order order,OrderDeliverySnapshot? snapshot);
    OfflinePaymentTransport? Current {get;}
    OfflinePaymentTransport? Find(Guid? version);
}

internal sealed class FixturePaymentAccess(OfflineMerchantRegistry merchants,DormantPaymentGate gate,IWebHostEnvironment environment,PaymentIntegrity? integrity=null):ILivePaymentAccess
{
    public PaymentIntegrity? Integrity=>integrity; // isolated disposable LocalDB only
    public bool Initiation=>gate.Initiation;
    public bool Reconciliation=>gate.Reconciliation;
    public OfflinePaymentTransport? Current=>merchants.Current;
    public bool AllowsOrder(long customer,Order order,OrderDeliverySnapshot? snapshot)=>true;
    public OfflinePaymentTransport? Find(Guid? version)=>merchants.Find(version);
    public bool Allows(KhatoonDbContext db)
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
}

// Only this factory is registered in the real application. The fake registry
// is internal and never selected from configuration. Defaults are OFF.
// Activation requires reviewed deployment configuration, never an admin form.
public sealed class PaymentRuntime:IDisposable,ILivePaymentAccess
{
    private readonly Dictionary<Guid,(IDisposable Gateway,OfflinePaymentTransport Binding)> merchants=[];
    private Guid? current;
    internal string? ApprovedPricingDigest {get;private set;}
    internal PaymentIntegrity? Integrity {get;private set;}
    internal PaymentPilot? Pilot {get;private set;}
    private bool publicCheckout;
    public bool AllowsCustomer(long customer)=>Initiation&&customer>0&&(publicCheckout||Pilot?.CustomerId==customer);
    internal bool AllowsCart(long customer,CartView cart)=>AllowsCustomer(customer)&&(publicCheckout?cart.Lines.All(x=>!PaymentPilot.IsTestSlug(x.Slug)):Pilot!.AllowsCart(customer,cart));
    internal bool AllowsQuote(long customer,DeliveryPayableQuote quote)=>AllowsCustomer(customer)&&(publicCheckout?!PaymentPilot.IsTestDelivery(quote.Identity.Title):Pilot!.AllowsQuote(customer,quote));
    internal bool AllowsDelivery(long customer,long methodId,string name)=>AllowsCustomer(customer)&&(publicCheckout?!PaymentPilot.IsTestDelivery(name):Pilot!.DeliveryMethodId==methodId&&PaymentPilot.IsTestDelivery(name));
    bool ILivePaymentAccess.AllowsOrder(long customer,Order order,OrderDeliverySnapshot? snapshot)=>AllowsCustomer(customer)&&(publicCheckout?order.Items.All(x=>!PaymentPilot.IsTestSlug(x.ProductSlug))&&!PaymentPilot.IsTestDelivery(snapshot?.MethodTitle):Pilot!.AllowsOrder(customer,order,snapshot));
    PaymentIntegrity? ILivePaymentAccess.Integrity=>Integrity;
    public bool Initiation {get;private set;}
    public bool Reconciliation {get;private set;}
    public bool Configured=>merchants.Count>0;
    private PaymentRuntime() { }
    private static bool ProductionDb(string? connection)
    {
        try
        {
            var c=new SqlConnectionStringBuilder(connection??"");
            return c.InitialCatalog.Equals("KhatoonEquipmentDb",StringComparison.OrdinalIgnoreCase)&&
                !string.IsNullOrWhiteSpace(c.DataSource)&&!c.DataSource.Contains("localdb",StringComparison.OrdinalIgnoreCase)&&
                c.AttachDBFilename.Length==0;
        }
        catch(ArgumentException){return false;}
    }
    public static PaymentRuntime Read(IConfiguration config,IWebHostEnvironment environment,ILoggerFactory? loggerFactory=null)
    {
        var runtime=new PaymentRuntime { Integrity=PaymentIntegrity.FromConfiguration(config), Pilot=PaymentPilot.Read(config), publicCheckout=config.GetValue<bool>("Payments:PublicCheckoutApproved") };
        var initiation=config.GetValue<bool>("Payments:EnableNewCheckout");
        var reconcile=config.GetValue<bool>("Payments:EnableReconciliation");
        if(initiation&&(runtime.publicCheckout==(runtime.Pilot is not null)))throw new InvalidOperationException("Exactly one reviewed public or restricted pilot checkout mode is required.");
        // No merchant values are read or transport constructed when disabled.
        if(!initiation&&!reconcile)return runtime;
        if(runtime.Integrity is null||!environment.IsProduction()||!reconcile||!config.GetValue<bool>("Payments:ActivationConfirmed")||
            !config.GetValue<bool>("Payments:CallbackLoggingReviewed")||!ProductionDb(config.GetConnectionString("KhatoonEquipmentDb")))
            throw new InvalidOperationException("Live payment activation prerequisites are not satisfied.");
        var expected=config["Payments:Integrity:ApprovedPricingDigest"];
        if(initiation&&!ApprovedPricePolicy.ValidDigest(expected))
            throw new InvalidOperationException("An independently reviewed pricing policy is required.");
        runtime.ApprovedPricingDigest=expected;
        var selectedProvider=config["Payments:Provider"]??"Zarinpal";
        if(selectedProvider is not ("Zarinpal" or "Zibal"))throw new InvalidOperationException("Unknown payment provider.");
        try
        {
            foreach(var provider in new[]{"Zarinpal","Zibal"})
            {
                var section=config.GetSection("Payments:"+provider);
                if(section["Mode"] is null or "Disabled")continue;
                if(section["Mode"]!="Live"||section["CallbackOrigin"]!="https://ariadamkhatoon.com")throw new InvalidOperationException("Canonical payment settings required.");
                foreach(var child in section.GetSection("Merchants").GetChildren())
                {
                    if(runtime.merchants.Count>=16||!Guid.TryParseExact(child.Key,"D",out var version)||version==Guid.Empty)
                        throw new InvalidOperationException("Invalid payment merchant version mapping.");
                    IDisposable gateway;OfflinePaymentTransport binding;
                    if(provider=="Zibal")
                    {
                        var id=child["MerchantId"];
                        if(!ZibalGateway.ValidMerchant(id)||MerchantVersionIdentity.DeriveZibal(id!)!=version)throw new InvalidOperationException("Invalid Zibal binding.");
                        var z=new ZibalGateway(id!,diagnostics:loggerFactory?.CreateLogger<ZibalGateway>());gateway=z;binding=new(version,z.RequestAsync,z.VerifyAsync,null,ZarinpalMode.ZibalLive);
                    }
                    else
                    {
                        var settings=ZarinpalGatewaySettings.Parse("Live",child["MerchantId"],section["CallbackOrigin"],false,true);
                        if(MerchantVersionIdentity.Derive(settings.MerchantId!)!=version)throw new InvalidOperationException("Invalid Zarinpal binding.");
                        var z=new ZarinpalGateway(settings);gateway=z;binding=new(version,z.RequestAsync,z.VerifyAsync,z.InquiryAsync);
                    }
                    if(!runtime.merchants.TryAdd(version,(gateway,binding))){gateway.Dispose();throw new InvalidOperationException("Duplicate payment merchant version.");}
                }
                if(provider==selectedProvider&&Guid.TryParseExact(section["CurrentVersion"],"D",out var selected)&&runtime.merchants.TryGetValue(selected,out var entry)&&
                    entry.Binding.Mode==(provider=="Zibal"?ZarinpalMode.ZibalLive:ZarinpalMode.Live))runtime.current=selected;
            }
            if(runtime.merchants.Count==0)throw new InvalidOperationException("No reviewed merchants.");
            if(initiation&&runtime.current is null)throw new InvalidOperationException("Current merchant version is not available.");
            runtime.Initiation=initiation;runtime.Reconciliation=reconcile;return runtime;
        }
        catch
        {
            runtime.Dispose();throw new InvalidOperationException("Invalid live payment configuration. Verify protected settings.");
        }
    }
    bool ILivePaymentAccess.Allows(KhatoonDbContext db)=>Reconciliation&&ProductionDb(db.Database.GetConnectionString());
    OfflinePaymentTransport? ILivePaymentAccess.Current=>current is Guid version?Find(version):null;
    OfflinePaymentTransport? ILivePaymentAccess.Find(Guid? version)=>Find(version);
    private OfflinePaymentTransport? Find(Guid? version)=>version is Guid v&&merchants.TryGetValue(v,out var entry)?entry.Binding:null;
    public void Dispose(){foreach(var m in merchants.Values)m.Gateway.Dispose();merchants.Clear();}
}
