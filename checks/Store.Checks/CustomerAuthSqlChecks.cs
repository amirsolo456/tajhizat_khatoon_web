using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;

internal static class CustomerAuthSqlChecks
{
    internal static async Task RunAsync(string mode)
    {
        if(Environment.GetEnvironmentVariable("KHATOON_INTEGRATION_TEST")!="disposable-ci")throw new InvalidOperationException("Disposable CI only");
        var cs=new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ConnectionStrings__KhatoonEquipmentDb")??"");
        if(cs.InitialCatalog!="KhatoonDisposableCi"||!cs.DataSource.StartsWith("127.0.0.1,",StringComparison.Ordinal))throw new InvalidOperationException("Refuse non-disposable database");
        await using var db=new KhatoonDbContext(new DbContextOptionsBuilder<KhatoonDbContext>().UseSqlServer(cs.ConnectionString).Options);
        if(mode=="expire")
        {
            var state=await db.CustomerOtps.SingleAsync(x=>x.Phone=="+989120000002");
            if(state.CodeHash is not {Length:64}||!state.CodeHash.All(Uri.IsHexDigit))throw new InvalidOperationException("OTP not persisted as hash");
            state.ExpiresUtc=DateTime.UtcNow.AddSeconds(-1);await db.SaveChangesAsync();
        }
        else if(mode=="resend")
        {
            var state=await db.CustomerOtps.SingleAsync(x=>x.Phone=="+989120000003");
            state.LastSentUtc=DateTime.UtcNow.AddSeconds(-61);await db.SaveChangesAsync();
        }
        else
        {
            if(await db.Customers.CountAsync(x=>x.Phone=="+989120000003")!=1)throw new InvalidOperationException("Expected one normalized customer");
            if(await db.Customers.AnyAsync(x=>x.Phone=="+989120000001"||x.Phone=="+989120000002"))throw new InvalidOperationException("Invalid codes created customers");
            if(await db.CustomerOtps.AnyAsync(x=>x.Phone=="+989120000003"&&x.CodeHash!=null))throw new InvalidOperationException("Consumed code still active");
            Console.WriteLine("PASS: persisted HMAC OTP, expiry, uniqueness, one-time consumption");
        }
    }
}
