using Store;
using Store.Data;
using Store.Services;
using Store.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddRazorPages();
builder.Services.AddDbContext<KhatoonDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("KhatoonEquipmentDb")));
builder.Services.AddIdentityCore<AdminUser>(options =>
{
    options.User.RequireUniqueEmail = true;
    options.Password.RequiredLength = 12;
    options.Password.RequireNonAlphanumeric = true;
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
})
.AddRoles<AdminRole>()
.AddSignInManager()
.AddEntityFrameworkStores<KhatoonDbContext>()
.AddDefaultTokenProviders();
builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = IdentityConstants.ApplicationScheme;
    options.DefaultChallengeScheme = IdentityConstants.ApplicationScheme;
    options.DefaultSignInScheme = IdentityConstants.ApplicationScheme;
}).AddIdentityCookies();
builder.Services.AddAuthorization(options => options.AddPolicy("AdminOnly", policy => policy.RequireRole("Administrator")));
builder.Services.ConfigureApplicationCookie(options => { options.LoginPath = "/account/login"; options.AccessDeniedPath = "/account/access-denied"; options.Cookie.Name = "Khatoon.Admin"; options.SlidingExpiration = true; options.ExpireTimeSpan = TimeSpan.FromHours(8); });
builder.Services.AddScoped<ICatalog, EfCatalog>();
builder.Services.AddScoped<HomepageCatalog>();
var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    using var scope = app.Services.CreateScope();
    var db = scope.ServiceProvider.GetRequiredService<KhatoonDbContext>();
    if (await db.Database.CanConnectAsync())
    {
        var migrations = await db.Database.GetAppliedMigrationsAsync();
        var pending = await db.Database.GetPendingMigrationsAsync();
        if (!migrations.Any() && pending.Any())
            throw new InvalidOperationException("KhatoonEquipmentDb exists without this project's migration history. Refusing to modify it.");
    }
    await db.Database.MigrateAsync();
    await DevelopmentSeeder.SeedAsync(db);
}

if (app.Environment.IsDevelopment())
{
    using var scope = app.Services.CreateScope();
    var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
    var email = configuration["AdminBootstrap:Email"];
    var password = configuration["AdminBootstrap:Password"];
    if (!string.IsNullOrWhiteSpace(email) && !string.IsNullOrWhiteSpace(password))
    {
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        var roles = scope.ServiceProvider.GetRequiredService<RoleManager<AdminRole>>();
        if (!await roles.RoleExistsAsync("Administrator")) await roles.CreateAsync(new AdminRole { Name = "Administrator" });
        var user = await users.FindByEmailAsync(email);
        if (user is null)
        {
            user = new AdminUser { UserName = email, Email = email, EmailConfirmed = true };
            var result = await users.CreateAsync(user, password);
            if (!result.Succeeded) throw new InvalidOperationException(string.Join("; ", result.Errors.Select(x => x.Description)));
            await users.AddToRoleAsync(user, "Administrator");
        }
    }
}

app.UseStatusCodePages();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.MapRazorPages();
var api = app.MapGroup("/api/catalog");
api.MapGet("/", async (ICatalog catalog, CancellationToken cancellationToken) =>
    Results.Ok(await catalog.GetItemsAsync(cancellationToken)));
api.MapGet("/{slug}", async (string slug, ICatalog catalog, CancellationToken cancellationToken) =>
    await catalog.FindAsync(slug, cancellationToken) is Store.Product p ? Results.Ok(p) : Results.NotFound());
app.Run();
