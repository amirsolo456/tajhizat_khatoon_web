using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace Store.Services;

public sealed record CartPriceState(CartAmounts? Amounts,bool CanReview,bool Changed,string? ReviewToken);

// A bounded, browser-local quote fingerprint, not a stored price, ownership credential,
// price lock, order authorization, or substitute for transactional checkout revalidation.
public sealed class CartPriceReview(IDataProtectionProvider protection,IWebHostEnvironment environment)
{
    public const string CookieName="Khatoon.CartQuote";
    private const string BaselinePurpose="Khatoon.CartQuote.Baseline.v1";
    private const string ReviewPurpose="Khatoon.CartQuote.Review.v1";
    private static readonly TimeSpan BaselineLifetime=TimeSpan.FromDays(30);
    private static readonly TimeSpan ReviewLifetime=TimeSpan.FromMinutes(15);
    private ITimeLimitedDataProtector Protector(string purpose)=>protection.CreateProtector(purpose).ToTimeLimitedDataProtector();
    private CookieOptions Options(HttpContext context)=>new(){HttpOnly=true,SameSite=SameSiteMode.Lax,Secure=context.Request.IsHttps||!environment.IsDevelopment(),IsEssential=true,Path="/cart"};
    internal static string? Snapshot(CartView cart,CartAmounts? amounts)
    {
        if(cart.CartId is not long id||cart.Lines.Count==0||amounts is null)return null;
        // Exact cart id and ordered SKU quantities and prices. No customer/phone information.
        var payload=JsonSerializer.SerializeToUtf8Bytes(cart.Lines.OrderBy(x=>x.VariantId)
            .Select(x=>new{x.VariantId,x.Quantity,x.RetailIrr,x.UnitIrr,x.Eligible,x.NeedsReview,x.MinimumOrderQuantity}));
        return id.ToString(CultureInfo.InvariantCulture)+"|"+Convert.ToHexString(SHA256.HashData(payload));
    }
    private string? Unprotect(string? raw,string purpose)
    {
        if(string.IsNullOrEmpty(raw)||raw.Length>1024)return null;
        try{return Protector(purpose).Unprotect(raw,out _);}
        catch(CryptographicException){return null;}
        catch(FormatException){return null;}
        catch(ArgumentException){return null;}
    }
    private void SaveBaseline(HttpContext context,string snapshot)
    {
        var opts=Options(context);opts.Expires=DateTimeOffset.UtcNow.Add(BaselineLifetime);
        context.Response.Cookies.Append(CookieName,Protector(BaselinePurpose).Protect(snapshot,BaselineLifetime),opts);
    }
    private static bool SameCart(string first,string second)
    {
        var i=first.IndexOf('|');var j=second.IndexOf('|');
        return i>0&&i==j&&first.AsSpan(0,i).SequenceEqual(second.AsSpan(0,j));
    }
    public CartPriceState Observe(HttpContext context,CartView cart)
    {
        var amounts=cart.Amounts;
        var current=Snapshot(cart,amounts);
        var canReview=current is not null&&!cart.NeedsReview&&!cart.MergePending;
        var baseline=Unprotect(context.Request.Cookies[CookieName],BaselinePurpose);
        if(cart.Lines.Count==0)
        {
            if(context.Request.Cookies.ContainsKey(CookieName))context.Response.Cookies.Delete(CookieName,Options(context));
            return new(null,false,false,null);
        }
        if(!canReview)return new(amounts,false,false,null);
        // First sight of a valid cart sets a comparison baseline only, never order acceptance.
        if(baseline is null||!SameCart(baseline,current!))
        {
            SaveBaseline(context,current!);
            return new(amounts,true,false,null);
        }
        var changed=!string.Equals(baseline,current,StringComparison.Ordinal);
        return new(amounts,true,changed,changed?Protector(ReviewPurpose).Protect(current!,ReviewLifetime):null);
    }
    internal bool IsAcknowledged(HttpContext context,CartView cart)
    {
        var current=Snapshot(cart,cart.Amounts);
        return !cart.NeedsReview&&!cart.MergePending&&current is not null
            &&string.Equals(current,Unprotect(context.Request.Cookies[CookieName],BaselinePurpose),StringComparison.Ordinal);
    }
    public bool Acknowledge(HttpContext context,CartView cart,string? token)
    {
        if(cart.NeedsReview||cart.MergePending)return false;
        var current=Snapshot(cart,cart.Amounts);
        var presented=Unprotect(token,ReviewPurpose);
        if(current is null||presented is null||!string.Equals(current,presented,StringComparison.Ordinal))return false;
        // Recompute on POST. A modified price, quantity, ownership or invalid line cannot ACK an old quote.
        SaveBaseline(context,current);return true;
    }
}
