namespace Store.Data;
public enum ReviewStatus { Pending=1, Approved=2, Rejected=3, Withdrawn=4 }
public sealed class ProductReview
{
    public long Id {get;set;}
    public long ProductId {get;set;}
    public Product Product {get;set;}=null!;
    public long CustomerId {get;set;}
    public Customer Customer {get;set;}=null!;
    public int Rating {get;set;}
    public string Text {get;set;}="";
    public ReviewStatus Status {get;set;}=ReviewStatus.Pending;
    public bool PublicConsent {get;set;}
    public DateTime CreatedUtc {get;set;}
    public DateTime SubmittedUtc {get;set;}
    public DateTime ModifiedUtc {get;set;}
    public DateTime? ModeratedUtc {get;set;}
    public DateTime? FeaturedUtc {get;set;}
    public long? ModeratedByAdminId {get;set;}
    public AdminUser? ModeratedByAdmin {get;set;}
    public string? ModerationReason {get;set;}
    public byte[] RowVersion {get;set;}=[];
}
