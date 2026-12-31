using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services;

public sealed record ReservationSetting(int Minutes,string Revision);
public sealed class OrderSettingsService(KhatoonDbContext db)
{
    public const int DefaultMinutes=30;
    public const int MaximumMinutes=1440;
    internal const string LockKey="KhatoonOrder:reservation";
    internal Task LockAsync(CancellationToken ct)=>LockAsync(db,ct);
    internal static Task LockAsync(KhatoonDbContext db,CancellationToken ct)=>db.Database.ExecuteSqlInterpolatedAsync($@"DECLARE @result int;
        EXEC @result = sys.sp_getapplock @Resource={LockKey}, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000;
        IF @result < 0 THROW 51004, 'Order lock unavailable', 1;",ct);
    public async Task<ReservationSetting> ReadAsync(CancellationToken ct)
    {
        var row=await db.OrderSettings.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==1,ct);
        return row is null?new(DefaultMinutes,""):new(row.ReservationMinutes,Convert.ToBase64String(row.RowVersion));
    }
    public async Task<bool> SaveAsync(int minutes,string? revision,string adminId,CancellationToken ct)
    {
        if(minutes<1||minutes>MaximumMinutes||string.IsNullOrWhiteSpace(adminId)||adminId.Length>100)return false;
        try
        {
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted,ct);
            await LockAsync(ct);
            var row=await db.OrderSettings.SingleOrDefaultAsync(x=>x.Id==1,ct);
            if(row is null)
            {
                if(!string.IsNullOrEmpty(revision))return false;
                row=new OrderSettings{Id=1};db.OrderSettings.Add(row);
            }
            else if(revision!=Convert.ToBase64String(row.RowVersion))return false;
            row.ReservationMinutes=minutes;row.ModifiedUtc=DateTime.UtcNow;row.ModifiedBy=adminId;
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return true;
        }
        catch(DbUpdateException){db.ChangeTracker.Clear();return false;}
        catch(SqlException){db.ChangeTracker.Clear();return false;}
    }
}
