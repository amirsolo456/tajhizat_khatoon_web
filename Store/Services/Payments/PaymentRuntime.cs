using Microsoft.Data.SqlClient;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services.Payments;

internal static class MerchantVersionIdentity
{
    internal static Guid Derive(string merchantId)
    {
        var canonical=Guid.ParseExact(merchantId,"D").ToString("D");
        var digest=SHA256.HashData(Encoding.UTF8.GetBytes("Khatoon.Zarinpal.Live.Merchant.v1|"+canonical));
        return new Guid(digest.AsSpan(0,16));
    }
}

internal interface ILivePaymentAccess
{
    bool Initiation {get;}
    bool Reconciliation {get;}
    bool Allows(KhatoonDbContext db);
    OfflinePaymentTransport? Current {get;}
    OfflinePaymentTransport? Find(Guid? version);
}

internal sealed class FixturePaymentAccess(OfflineMerchantRegistry merchants,DormantPaymentGate gate,IWebHostEnvironment environment):ILivePaymentAccess
{
    public bool Initiation=>gate.Initiation;
    public bool Reconciliation=>gate.Reconciliation;
    public OfflinePaymentTransport? Current=>merchants.Current;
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
    private readonly Dictionary<Guid,(ZarinpalGateway Gateway,OfflinePaymentTransport Binding)> merchants=[];
    private Guid? current;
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
    public static PaymentRuntime Read(IConfiguration config,IWebHostEnvironment environment)
    {
        var runtime=new PaymentRuntime();
        var initiation=config.GetValue<bool>("Payments:EnableNewCheckout");
        var reconcile=config.GetValue<bool>("Payments:EnableReconciliation");
        // No merchant values are read or transport constructed when disabled.
        if(!initiation&&!reconcile)return runtime;
        if(!environment.IsProduction()||!reconcile||!config.GetValue<bool>("Payments:ActivationConfirmed")||
            !config.GetValue<bool>("Payments:CallbackLoggingReviewed")||!ProductionDb(config.GetConnectionString("KhatoonEquipmentDb")))
            throw new InvalidOperationException("Live payment activation prerequisites are not satisfied.");
        var section=config.GetSection("Payments:Zarinpal");
        if(section["Mode"]!="Live"||section["CallbackOrigin"]!="https://ariadamkhatoon.com")
            throw new InvalidOperationException("Live payment requires reviewed canonical HTTPS configuration.");
        try
        {
            foreach(var child in section.GetSection("Merchants").GetChildren())
            {
                if(runtime.merchants.Count>=16||!Guid.TryParseExact(child.Key,"D",out var version)||version==Guid.Empty)
                    throw new InvalidOperationException("Invalid payment merchant version mapping.");
                var settings=ZarinpalGatewaySettings.Parse("Live",child["MerchantId"],section["CallbackOrigin"],false,true);
                if(MerchantVersionIdentity.Derive(settings.MerchantId!)!=version)throw new InvalidOperationException("Merchant version identity does not match configured merchant.");
                var gateway=new ZarinpalGateway(settings);
                if(!runtime.merchants.TryAdd(version,(gateway,new OfflinePaymentTransport(version,gateway.RequestAsync,gateway.VerifyAsync,gateway.InquiryAsync))))
                {gateway.Dispose();throw new InvalidOperationException("Duplicate payment merchant version.");}
            }
            if(runtime.merchants.Count==0)throw new InvalidOperationException("No reviewed merchant versions configured.");
            if(Guid.TryParseExact(section["CurrentVersion"],"D",out var selected)&&runtime.merchants.ContainsKey(selected))runtime.current=selected;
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
