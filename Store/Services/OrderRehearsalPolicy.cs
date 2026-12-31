using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services;

// Explicit opt-in and named isolated database; the actual main DB and Production
// cannot create a rehearsal order even if someone changes the feature flag.
public sealed class OrderRehearsalPolicy(KhatoonDbContext db,IConfiguration config,IWebHostEnvironment environment)
{
    public bool IsRehearsalDatabase
    {
        get
        {
            if(!environment.IsDevelopment())return false;
            var connection=new SqlConnectionStringBuilder(db.Database.GetConnectionString()??"");
            var name=connection.InitialCatalog;
            if(name.Equals("KhatoonDisposableCi",StringComparison.Ordinal))return connection.DataSource.StartsWith("127.0.0.1,",StringComparison.Ordinal);
            return connection.DataSource.Equals(@"(localdb)\MSSQLLocalDB",StringComparison.OrdinalIgnoreCase)
                &&(name.Equals("KhatoonEquipmentDb_Rehearsal",StringComparison.OrdinalIgnoreCase)
                ||name.StartsWith("KhatoonEquipmentDb_Upgrade_",StringComparison.OrdinalIgnoreCase));
        }
    }
    public bool Enabled=>IsRehearsalDatabase&&config.GetValue<bool>("Orders:EnableRehearsal");
}
