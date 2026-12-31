namespace Store.Data;

public enum PublicInformationKind : byte
{
    About = 1,
    Contact = 2,
    Shipping = 3,
    Returns = 4,
    Warranty = 5,
    Privacy = 6,
    Terms = 7
}

// Each allowed kind has one fixed, independently published page. No content is seeded.
public sealed class PublicInformationPage
{
    public PublicInformationKind Kind { get; set; }
    public string Title { get; set; } = "";
    public string? Summary { get; set; }
    public string Body { get; set; } = "";
    public bool IsPublished { get; set; }
    public DateTime? PublishedUtc { get; set; }
    public DateTime ModifiedUtc { get; set; }
    public long ModifiedByAdminId { get; set; }
    public AdminUser ModifiedByAdmin { get; set; } = null!;
    public byte[] RowVersion { get; set; } = [];
}
