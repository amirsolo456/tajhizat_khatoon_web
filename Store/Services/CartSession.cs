using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;

namespace Store.Services;

internal sealed record GuestCartIdentity(string Token,string Hash,DateTime ExpiresUtc);
internal sealed record CartOwner(long? CustomerId,GuestCartIdentity? Guest)
{
    public string LockKey=>CustomerId is long id?"KhatoonCart:customer:"+id.ToString(CultureInfo.InvariantCulture):"KhatoonCart:guest:"+Guest!.Hash;
}

// The bearer token is random and additionally protected by ASP.NET Data Protection.
// SQL only stores its SHA-256 digest; no client-supplied user/cart id identifies ownership.
public sealed class CartSession(IDataProtectionProvider protection,IWebHostEnvironment environment)
{
    public const string CookieName="Khatoon.Cart";
    private const string Purpose="Khatoon.Cart.v1";
    private static string Hash(string token)=>Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(token)));
    private static bool ValidToken(string token)=>token.Length==64&&token.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');
    internal GuestCartIdentity? ReadGuest(HttpContext context)
    {
        if(!context.Request.Cookies.TryGetValue(CookieName,out var raw)||raw.Length>1024)return null;
        try
        {
            var parts=protection.CreateProtector(Purpose).Unprotect(raw).Split('|');
            if(parts.Length!=2||!ValidToken(parts[0])||!long.TryParse(parts[1],NumberStyles.None,CultureInfo.InvariantCulture,out var seconds))return null;
            var expiry=DateTimeOffset.FromUnixTimeSeconds(seconds).UtcDateTime;
            return expiry>DateTime.UtcNow?new(parts[0],Hash(parts[0]),expiry):null;
        }
        catch(CryptographicException){return null;}
        catch(FormatException){return null;}
        catch(ArgumentException){return null;}
    }
    internal static GuestCartIdentity NewGuest()
    {
        var value=Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        var expiry=DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.AddDays(30).ToUnixTimeSeconds()).UtcDateTime;
        return new(value,Hash(value),expiry);
    }
    internal async Task<CartOwner?> OwnerAsync(HttpContext context)
    {
        var result=await context.AuthenticateAsync(CustomerPhoneAuth.Scheme);
        if(result.Succeeded&&long.TryParse(result.Principal?.FindFirst(CustomerPhoneAuth.CustomerClaim)?.Value,NumberStyles.None,CultureInfo.InvariantCulture,out var id)&&id>0)
            return new(id,null);
        return ReadGuest(context) is {} guest?new(null,guest):null;
    }
    private CookieOptions Options(HttpContext context)=>new(){HttpOnly=true,SameSite=SameSiteMode.Lax,Secure=context.Request.IsHttps||!environment.IsDevelopment(),IsEssential=true,Path="/"};
    internal void WriteGuest(HttpContext context,GuestCartIdentity guest)
    {
        var value=protection.CreateProtector(Purpose).Protect(guest.Token+"|"+new DateTimeOffset(guest.ExpiresUtc).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
        var options=Options(context);options.Expires=guest.ExpiresUtc;
        context.Response.Cookies.Append(CookieName,value,options);
    }
    internal void ClearGuest(HttpContext context)=>context.Response.Cookies.Delete(CookieName,Options(context));
    // Issue a browser identity on the product page; no database row is created until an eligible add.
    public async Task EnsureGuestAsync(HttpContext context)
    {
        if(await OwnerAsync(context) is null)WriteGuest(context,NewGuest());
    }
}
