namespace Store.Data;

public sealed class StoreBranding
{
    public const string DefaultLogo = "/images/branding/khatoon-logo.webp";
    public int Id {get;set;} = 1;
    public string LogoReference {get;set;} = DefaultLogo;
    public string? InstagramUrl {get;set;}
    public string? WhatsAppUrl {get;set;}
    public string? YouTubeUrl {get;set;}
    public string? RubikaUrl {get;set;}
    public DateTime ModifiedUtc {get;set;}
    public string? ModifiedBy {get;set;}
    public byte[] RowVersion {get;set;} = [];
}
