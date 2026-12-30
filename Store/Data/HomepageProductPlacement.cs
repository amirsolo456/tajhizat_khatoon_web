namespace Store.Data;

public sealed class HomepageProductPlacement
{
    public HomepageProductGroup Group { get; set; }
    public long ProductId { get; set; }
    public Product Product { get; set; } = null!;
    public int SortOrder { get; set; }
}
