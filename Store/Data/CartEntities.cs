namespace Store.Data;

public enum CartStatus : byte { Active = 1, Merged = 2, Expired = 3 }

public sealed class Cart
{
    public long Id { get; set; }
    public long? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public string? GuestTokenHash { get; set; }
    public CartStatus Status { get; set; } = CartStatus.Active;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime ModifiedUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ExpiresUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
    public ICollection<CartItem> Items { get; } = new List<CartItem>();
}

public sealed class CartItem
{
    public long CartId { get; set; }
    public Cart Cart { get; set; } = null!;
    public long ProductVariantId { get; set; }
    public ProductVariant Variant { get; set; } = null!;
    public int Quantity { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime ModifiedUtc { get; set; } = DateTime.UtcNow;
}
