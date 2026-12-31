using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;
using System.Text.RegularExpressions;

namespace Store.Services;

// Explicit opt-in and precisely named isolated database; actual original DB
// and Production cannot create rehearsal orders even with a changed flag.
public sealed partial class OrderRehearsalPolicy(KhatoonDbContext db,IConfiguration config,IWebHostEnvironment environment)
{
    [GeneratedRegex(@"\AKhatoonEquipmentDb_Upgrade_[0-9]{8}_[0-9]{6}_[a-f0-9]{8}\z",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase)]
    private static partial Regex RestoredCopy();
    [GeneratedRegex(@"\A127\.0\.0\.1,([0-9]{1,5})\z",RegexOptions.CultureInvariant)]
    private static partial Regex CiLoopback();
    public bool IsRehearsalDatabase
    {
        get
        {
            if(!environment.IsDevelopment())return false;
            try
            {
                var connection=new SqlConnectionStringBuilder(db.Database.GetConnectionString()??"");
                var name=connection.InitialCatalog;
                if(name.Equals("KhatoonDisposableCi",StringComparison.Ordinal))
                {
                    var match=CiLoopback().Match(connection.DataSource);
                    return match.Success&&int.TryParse(match.Groups[1].Value,out var port)&&port is >=1 and <=65535;
                }
                return connection.DataSource.Equals(@"(localdb)\MSSQLLocalDB",StringComparison.OrdinalIgnoreCase)
                    &&(name.Equals("KhatoonEquipmentDb_Rehearsal",StringComparison.OrdinalIgnoreCase)||RestoredCopy().IsMatch(name));
            }
            catch(ArgumentException){return false;}
        }
    }
    public bool Enabled=>IsRehearsalDatabase&&config.GetValue<bool>("Orders:EnableRehearsal");
}
