namespace Store.Data;

public enum OrderStatus : byte { Reserved=1, Cancelled=2, Expired=3, Paid=4 }
public enum OrderReservationStatus : byte { Held=1, Released=2, Consumed=3 }

public sealed class Order
{
    public long Id {get;set;}
    public long CustomerId {get;set;}
    public Customer Customer {get;set;}=null!;
    public long CartId {get;set;}
    public Cart Cart {get;set;}=null!;
    public Guid OperationId {get;set;}
    public string Number {get;set;}="";
    public OrderStatus Status {get;set;}
    // This milestone produces rehearsal-only orders; never a live sale.
    public bool IsRehearsal {get;set;}
    public long SourceAddressId {get;set;}
    public string AddressTitle {get;set;}="";
    public string RecipientName {get;set;}="";
    public string RecipientPhone {get;set;}="";
    public string Province {get;set;}="";
    public string City {get;set;}="";
    public string AddressLine {get;set;}="";
    public string? Plaque {get;set;}
    public string? Unit {get;set;}
    public string PostalCode {get;set;}="";
    public long RetailIrr {get;set;}
    public long TotalIrr {get;set;}
    public long DiscountIrr {get;set;}
    public long PremiumIrr {get;set;}
    public DateTime CreatedUtc {get;set;}
    public DateTime ExpiresUtc {get;set;}
    public DateTime ModifiedUtc {get;set;}
    public string? PaymentReference {get;set;}
    public byte[] RowVersion {get;set;}=[];
    public ICollection<OrderItem> Items {get;}=[];
}
public sealed class OrderItem
{
    public long OrderId {get;set;}
    public Order Order {get;set;}=null!;
    public long ProductVariantId {get;set;}
    public ProductVariant Variant {get;set;}=null!;
    public string ProductName {get;set;}="";
    public string ProductSlug {get;set;}="";
    public string Sku {get;set;}="";
    public string VariantLabel {get;set;}="";
    public int Quantity {get;set;}
    public long RetailUnitIrr {get;set;}
    public long UnitIrr {get;set;}
    public long TotalIrr {get;set;}
    public long DiscountIrr {get;set;}
    public long PremiumIrr {get;set;}
}
public sealed class OrderReservation
{
    public long OrderId {get;set;}
    public long ProductVariantId {get;set;}
    public long WarehouseId {get;set;}
    public int Quantity {get;set;}
    public OrderReservationStatus Status {get;set;}
    public DateTime CreatedUtc {get;set;}
    public DateTime? CompletedUtc {get;set;}
}
public sealed class OrderSettings
{
    public int Id {get;set;}
    public int ReservationMinutes {get;set;}
    public DateTime ModifiedUtc {get;set;}
    public string ModifiedBy {get;set;}="";
    public byte[] RowVersion {get;set;}=[];
}
