using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services;

/// <summary>A bounded, read-only snapshot of basic dependencies; not a provider, purchase or backup check.</summary>
public sealed class StoreReadiness(IServiceScopeFactory scopes,IConfiguration configuration,IWebHostEnvironment environment)
{
    private readonly SemaphoreSlim gate=new(1,1);
    // No disk or database mutation. Only a genuine exact migration history is ready.
    public async Task<bool> CheckAsync(CancellationToken requestCt)
    {
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(requestCt);
        limit.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            if(!await gate.WaitAsync(TimeSpan.FromMilliseconds(250),limit.Token))return false;
        }
        catch(OperationCanceledException){return false;}
        try
        {
            if(string.IsNullOrWhiteSpace(configuration.GetConnectionString("KhatoonEquipmentDb")))return false;
            using var scope=scopes.CreateScope();
            var storage=scope.ServiceProvider.GetRequiredService<MediaStorage>();
            // An unprovisioned/default production media root must not report ready.
            if(environment.IsProduction()&&string.IsNullOrWhiteSpace(configuration["Media:StoragePath"]))return false;
            if(!OrdinaryDirectory(storage.StorageRoot))return false;
            if(environment.IsProduction()&&OperatingSystem.IsWindows())
            {
                // Single-machine Windows IIS requires the separately protected key ring.
                // Its ACL and DPAPI validity are independently checked at application startup.
                if(string.IsNullOrWhiteSpace(configuration[PersistentSessionKeys.NameKey])||
                   !OrdinaryDirectory(configuration[PersistentSessionKeys.PathKey]))return false;
            }
            var db=scope.ServiceProvider.GetRequiredService<KhatoonDbContext>();
            db.Database.SetCommandTimeout(3);
            var expected=db.Database.GetMigrations().ToArray();
            if(expected.Length==0)return false;
            var applied=(await db.Database.GetAppliedMigrationsAsync(limit.Token)).ToArray();
            return expected.SequenceEqual(applied,StringComparer.Ordinal);
        }
        // Public status is intentionally generic. Never echo connection errors, paths,
        // migration IDs, configuration, customer data or provider state.
        catch(Exception){return false;}
        finally{gate.Release();}
    }

    private static bool OrdinaryDirectory(string? path)
    {
        if(string.IsNullOrWhiteSpace(path)||!Path.IsPathFullyQualified(path))return false;
        for(DirectoryInfo? dir=new(Path.GetFullPath(path));dir is not null;dir=dir.Parent)
            if(!dir.Exists||(dir.Attributes&FileAttributes.ReparsePoint)!=0)return false;
        return true;
    }
}
