namespace Store;

// Shared storefront presentation; does not modify or create media files.
public enum ProductImageMode { Card, Featured, Detail, Cart, Category, Thumbnail }
public sealed record ProductImageView(string Url,string Alt,ProductImageMode Mode,bool Lazy=true,int? Size=null,string? ExtraClass=null);
