namespace Store.Data;

/// <summary>Immutable physical stock receipt. Commercial payment/accounting is a separate concern.</summary>
public sealed class StockPurchaseReceipt
{
    public Guid OperationId { get; set; }
    public string SupplierName { get; set; } = "";
    public string? SupplierInvoiceNumber { get; set; }
    public DateOnly PurchaseDate { get; set; }
    public long AdministratorId { get; set; }
    public AdminUser Administrator { get; set; } = null!;
    public DateTime CreatedUtc { get; set; }
    public int LineCount { get; set; }
    public long TotalCostIrr { get; set; }
    public ICollection<StockPurchaseReceiptLine> Lines { get; } = [];
}

public sealed class StockPurchaseReceiptLine
{
    public Guid OperationId { get; set; }
    public byte LineNumber { get; set; }
    public StockPurchaseReceipt Receipt { get; set; } = null!;
    public long MovementId { get; set; }
    public InventoryTransaction Movement { get; set; } = null!;
    public string ProductName { get; set; } = "";
    public string Sku { get; set; } = "";
    public string WarehouseName { get; set; } = "";
    public long UnitCostIrr { get; set; }
}
