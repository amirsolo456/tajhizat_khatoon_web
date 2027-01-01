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
        // The real admin HTTP tests have already created these products and variants.
        // Confirm exact durable codes and absence of rejected duplicate/invalid drafts in SQL Server.
        var generatedProducts=await db.ProductVariants.AsNoTracking().Where(v=>v.Product.Slug.StartsWith("ci-auto-sku-"))
            .Select(v=>new{v.Product.Slug,v.Sku}).ToListAsync();
        var generatedVariants=await db.ProductVariants.AsNoTracking().Where(v=>v.Product.Slug=="ci-c-test"&&v.Model!=null&&v.Model.StartsWith("CI Auto Variant"))
            .Select(v=>new{v.Sku,v.IsArchived}).ToListAsync();
        var codes=generatedProducts.Select(v=>v.Sku).Concat(generatedVariants.Select(v=>v.Sku)).ToArray();
        if(generatedProducts.Count!=3||generatedProducts.Select(v=>v.Slug).Distinct().Count()!=3||
            generatedVariants.Count!=2||generatedVariants.Any(v=>!v.IsArchived)||
            codes.Any(v=>!System.Text.RegularExpressions.Regex.IsMatch(v,@"^KHT-[A-F0-9]{20}$"))||codes.Distinct().Count()!=5)
            throw new InvalidOperationException("Automatic SKU SQL persistence or uniqueness invariant failed.");
        Console.WriteLine("PASS: actual SQL Server persisted five globally unique automatic product and variant SKUs; invalid drafts and archived duplicate reuse rejected");
        var email="ci-nonadmin@example.invalid";
        var user=new AdminUser{Email=email,UserName=email,NormalizedEmail=email.ToUpperInvariant(),NormalizedUserName=email.ToUpperInvariant(),
            EmailConfirmed=true,SecurityStamp=Guid.NewGuid().ToString("N"),ConcurrencyStamp=Guid.NewGuid().ToString("N"),LockoutEnabled=true};
        user.PasswordHash=new PasswordHasher<AdminUser>().HashPassword(user,password);
        db.Users.Add(user);await db.SaveChangesAsync();
        if(await db.UserRoles.AnyAsync(x=>x.UserId==user.Id))throw new InvalidOperationException("Fixture must not have administrator role.");
        Console.WriteLine("PASS: disposable authenticated non-administrator fixture");
    }
}
