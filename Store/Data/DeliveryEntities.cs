namespace Store.Data;
public enum DeliveryMethodKind : byte { FixedFee=1, Pickup=2, ManualQuote=3 }

// Configuration only. No order, payment or shipment is created by enabling a method.
public sealed class DeliveryMethod
{
    public long Id {get;set;}
    public string Name {get;set;}="";
    public DeliveryMethodKind Kind {get;set;}
    public long? FeeIrr {get;set;}
    public bool ZeroFeeConfirmed {get;set;}
    public bool Nationwide {get;set;}
    public bool IsEnabled {get;set;}
    public int SortOrder {get;set;}
    public string? Instructions {get;set;}
    public DateTime CreatedUtc {get;set;}
    public DateTime ModifiedUtc {get;set;}
    public long ModifiedByAdminId {get;set;}
    public AdminUser ModifiedByAdmin {get;set;}=null!;
    public byte[] RowVersion {get;set;}=[];
    public ICollection<DeliveryCoverage> Coverage {get;}=[];
}
public sealed class DeliveryCoverage
{
    public long DeliveryMethodId {get;set;}
    public DeliveryMethod DeliveryMethod {get;set;}=null!;
    public string ProvinceKey {get;set;}="";
    public string CityKey {get;set;}=""; // empty means the explicitly listed province, not all destinations
    public string ProvinceName {get;set;}="";
    public string? CityName {get;set;}
}
