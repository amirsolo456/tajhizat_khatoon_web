using Store.Data;

namespace Store.Services;

public sealed record SocialLinks(string? Instagram=null,string? WhatsApp=null,string? YouTube=null,string? Rubika=null)
{
    public bool Any => Instagram is not null || WhatsApp is not null || YouTube is not null || Rubika is not null;
    public static SocialLinks From(StoreBranding? row)=>new(
        Safe("instagram",row?.InstagramUrl),Safe("whatsapp",row?.WhatsAppUrl),
        Safe("youtube",row?.YouTubeUrl),Safe("rubika",row?.RubikaUrl));
    private static string? Safe(string platform,string? value)=>TryNormalize(platform,value,out var url)?url:null;
    public static bool TryNormalize(string platform,string? value,out string? url)
    {
        url=null;
        if(string.IsNullOrWhiteSpace(value))return true;
        value=value.Trim();
        if(value.Length>512||value.Any(char.IsControl)||value.Contains('\\')||
           !Uri.TryCreate(value,UriKind.Absolute,out var uri)||uri.Scheme!=Uri.UriSchemeHttps||
           !uri.IsDefaultPort||uri.UserInfo.Length!=0||uri.AbsolutePath=="/"&&uri.Query.Length==0)return false;
        string[] allowed=platform switch
        {
            "instagram"=>["instagram.com","www.instagram.com"],
            "whatsapp"=>["whatsapp.com","www.whatsapp.com","wa.me","api.whatsapp.com","chat.whatsapp.com"],
            "youtube"=>["youtube.com","www.youtube.com","m.youtube.com","youtu.be"],
            "rubika"=>["rubika.ir","www.rubika.ir","go.rubika.ir","web.rubika.ir"],
            _=>[]
        };
        if(!allowed.Contains(uri.IdnHost,StringComparer.OrdinalIgnoreCase)||uri.AbsoluteUri.Length>512)return false;
        url=uri.AbsoluteUri;return true;
    }
    public bool TryValidate(out SocialLinks normalized)
    {
        var i=TryNormalize("instagram",Instagram,out var instagram);
        var w=TryNormalize("whatsapp",WhatsApp,out var whatsapp);
        var y=TryNormalize("youtube",YouTube,out var youtube);
        var r=TryNormalize("rubika",Rubika,out var rubika);
        normalized=new(instagram,whatsapp,youtube,rubika);
        return i&&w&&y&&r;
    }
}
