using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Store.Data;

namespace Store.Services.Payments;

// The expected digest is supplied by a trusted operator after reviewing an export,
// not generated or accepted from the database, browser, or an admin web request.
// A sale uses the exact approved price/identity/delivery rules. Inventory changes
// are deliberately excluded; legitimate pricing changes require reapproval.
internal static class ApprovedPricePolicy
{
    private const int MaxRows=20000;
    internal sealed record Export(byte[] Document,string Digest);
    internal static bool ValidDigest(string? digest)=>digest is {Length:64}&&digest.All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F');
    internal static bool Equal(string? expected,string actual)=>
        ValidDigest(expected)&&ValidDigest(actual)&&CryptographicOperations.FixedTimeEquals(Convert.FromHexString(expected!),Convert.FromHexString(actual));
    private static async Task<T[]> BoundedAsync<T>(IQueryable<T> query,CancellationToken ct)
    {
        var result=await query.Take(MaxRows+1).ToArrayAsync(ct);
        if(result.Length>MaxRows)throw new InvalidOperationException("Price policy exceeds reviewed capacity.");
        return result;
    }

    // Call inside a serializable transaction (same transaction as checkout's
    // authoritative cart and delivery re-read), to prevent a race with repricing.
    internal static async Task<Export> CaptureAsync(KhatoonDbContext db,CancellationToken ct)
    {
        if(db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel!=IsolationLevel.Serializable)
            throw new InvalidOperationException("Price policy review requires a serializable transaction.");
        var products=await BoundedAsync(db.Products.AsNoTracking().OrderBy(x=>x.Id)
            .Select(x=>new{x.Id,x.PersianName,x.Slug,x.IsPublished,x.IsActive,x.IsArchived,x.MinimumOrderQuantity}),ct);
        var variants=await BoundedAsync(db.ProductVariants.AsNoTracking().OrderBy(x=>x.Id)
            .Select(x=>new{x.Id,x.ProductId,x.Sku,x.Model,x.Color,x.Capacity,x.Power,x.Size,x.RetailPriceIrr,x.IsActive,x.IsArchived}),ct);
        var tiers=await BoundedAsync(db.PriceTiers.AsNoTracking().OrderBy(x=>x.Id)
            .Select(x=>new{x.Id,x.ProductVariantId,x.MinimumQuantity,x.MaximumQuantity,x.PriceIrr,x.ValidFromUtc,x.ValidToUtc,x.IsActive,x.IsArchived}),ct);
        var attributes=await BoundedAsync(db.VariantAttributeValues.AsNoTracking().OrderBy(x=>x.ProductVariantId).ThenBy(x=>x.AttributeValueId)
            .Select(x=>new{x.ProductVariantId,x.AttributeValueId,x.AttributeValue.Value,x.AttributeValue.IsActive,x.AttributeValue.IsArchived,
                DefinitionId=x.AttributeValue.AttributeDefinitionId,DefinitionName=x.AttributeValue.Definition.Name,
                DefinitionActive=x.AttributeValue.Definition.IsActive,DefinitionArchived=x.AttributeValue.Definition.IsArchived}),ct);
        var methods=await BoundedAsync(db.DeliveryMethods.AsNoTracking().OrderBy(x=>x.Id)
            .Select(x=>new{x.Id,x.Name,x.Kind,x.FeeIrr,x.ZeroFeeConfirmed,x.Nationwide,x.IsEnabled,x.Instructions}),ct);
        // Ordinal in-memory ordering makes the policy independent of SQL collation.
        var coverage=await BoundedAsync(db.DeliveryCoverages.AsNoTracking().OrderBy(x=>x.DeliveryMethodId).ThenBy(x=>x.ProvinceKey).ThenBy(x=>x.CityKey)
            .Select(x=>new{x.DeliveryMethodId,x.ProvinceKey,x.CityKey}),ct);
        var bytes=JsonSerializer.SerializeToUtf8Bytes(new{Version=3,PricingRule="LastEffectiveTierContinues;MinimumOrderUnitReference",Products=products,Variants=variants,Tiers=tiers,
            Attributes=attributes,Methods=methods,Coverage=coverage.OrderBy(x=>x.DeliveryMethodId)
                .ThenBy(x=>x.ProvinceKey,StringComparer.Ordinal).ThenBy(x=>x.CityKey,StringComparer.Ordinal).ToArray()});
        return new(bytes,Convert.ToHexString(SHA256.HashData(bytes)));
    }

    internal static async Task<bool> MatchesAsync(KhatoonDbContext db,string? expected,CancellationToken ct)
    {
        if(!ValidDigest(expected))return false;
        try
        {
            if(db.Database.CurrentTransaction is not null)return Equal(expected,(await CaptureAsync(db,ct)).Digest);
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            var valid=Equal(expected,(await CaptureAsync(db,ct)).Digest);
            await tx.CommitAsync(ct);return valid;
        }
        catch(InvalidOperationException){return false;}
    }
}
