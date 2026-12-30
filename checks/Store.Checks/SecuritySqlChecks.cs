using Microsoft.AspNetCore.Identity;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;

internal static class SecuritySqlChecks
{
    internal static async Task CreateNonAdministratorAsync()
    {
        if(Environment.GetEnvironmentVariable("KHATOON_INTEGRATION_TEST")!="disposable-ci")throw new InvalidOperationException("Disposable CI only");
        var cs=new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ConnectionStrings__KhatoonEquipmentDb")??"");
        if(cs.InitialCatalog!="KhatoonDisposableCi"||!cs.DataSource.StartsWith("127.0.0.1,",StringComparison.Ordinal))throw new InvalidOperationException("Refuse non-disposable database");
        var password=Environment.GetEnvironmentVariable("KHATOON_CI_NONADMIN_PASSWORD")??throw new InvalidOperationException("Missing masked disposable secret");
        var options=new DbContextOptionsBuilder<KhatoonDbContext>().UseSqlServer(cs.ConnectionString).Options;
        await using var db=new KhatoonDbContext(options);
        var email="ci-nonadmin@example.invalid";
        var user=new AdminUser{Email=email,UserName=email,NormalizedEmail=email.ToUpperInvariant(),NormalizedUserName=email.ToUpperInvariant(),
            EmailConfirmed=true,SecurityStamp=Guid.NewGuid().ToString("N"),ConcurrencyStamp=Guid.NewGuid().ToString("N"),LockoutEnabled=true};
        user.PasswordHash=new PasswordHasher<AdminUser>().HashPassword(user,password);
        db.Users.Add(user);await db.SaveChangesAsync();
        if(await db.UserRoles.AnyAsync(x=>x.UserId==user.Id))throw new InvalidOperationException("Fixture must not have administrator role.");
        Console.WriteLine("PASS: disposable authenticated non-administrator fixture");
    }
}
