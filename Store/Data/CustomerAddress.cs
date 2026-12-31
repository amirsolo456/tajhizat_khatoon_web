namespace Store.Data;

public sealed class CustomerAddress
{
    public long Id { get; set; }
    public long CustomerId { get; set; }
    public Customer Customer { get; set; } = null!;
    public string Title { get; set; } = "";
    public string RecipientName { get; set; } = "";
    public string RecipientPhone { get; set; } = "";
    public string Province { get; set; } = "";
    public string City { get; set; } = "";
    public string AddressLine { get; set; } = "";
    public string? Plaque { get; set; }
    public string? Unit { get; set; }
    public string PostalCode { get; set; } = "";
    public bool IsDefault { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime ModifiedUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
