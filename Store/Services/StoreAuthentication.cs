using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services;

// Verbatim authentication registrations shared with the disposable test harness.
// The persistence fix does not alter schemes, cookie flags, expiry or validation.
internal static class StoreAuthentication
{
    internal static void AddStoreAuthentication(this IServiceCollection services,IWebHostEnvironment environment)
    {
        services.AddScoped<AdminSmsAuth>();
        services.AddIdentityCore<AdminUser>(options =>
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
        services.AddAuthentication(options =>
        {
            options.DefaultAuthenticateScheme = IdentityConstants.ApplicationScheme;
            options.DefaultChallengeScheme = IdentityConstants.ApplicationScheme;
            options.DefaultSignInScheme = IdentityConstants.ApplicationScheme;
        }).AddIdentityCookies();
        services.AddAuthentication().AddCookie(CustomerPhoneAuth.Scheme,options=>
        {
            options.Cookie.Name="Khatoon.Customer";
            options.Cookie.HttpOnly=true;
            options.Cookie.SameSite=SameSiteMode.Lax;
            options.Cookie.SecurePolicy=environment.IsDevelopment()?CookieSecurePolicy.SameAsRequest:CookieSecurePolicy.Always;
            options.LoginPath="/customer/login";
            options.AccessDeniedPath="/customer/login";
            options.SlidingExpiration=false;
            options.ExpireTimeSpan=TimeSpan.FromDays(7);
            options.Events.OnValidatePrincipal=async context=>
            {
                var claim=context.Principal?.FindFirst(CustomerPhoneAuth.CustomerClaim)?.Value;
                var db=context.HttpContext.RequestServices.GetRequiredService<KhatoonDbContext>();
                if(!long.TryParse(claim,out var id)||!await db.Customers.AsNoTracking().AnyAsync(x=>x.Id==id&&x.IsActive,context.HttpContext.RequestAborted))
                {context.RejectPrincipal();await context.HttpContext.SignOutAsync(CustomerPhoneAuth.Scheme);}
            };
        });
        services.AddAuthorization(options =>
        {
            options.AddPolicy("AdminOnly",policy=>policy.AddAuthenticationSchemes(IdentityConstants.ApplicationScheme).RequireRole("Administrator"));
            options.AddPolicy("CustomerOnly",policy=>policy.AddAuthenticationSchemes(CustomerPhoneAuth.Scheme).RequireAuthenticatedUser().RequireClaim(CustomerPhoneAuth.CustomerClaim));
        });
        services.ConfigureApplicationCookie(options =>
        {
            options.LoginPath = "/account/login";
            options.AccessDeniedPath = "/account/access-denied";
            options.Cookie.Name = "Khatoon.Admin";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = environment.IsDevelopment()
                ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            options.SlidingExpiration = true;
            options.ExpireTimeSpan = TimeSpan.FromHours(8);
            var defaultValidation=options.Events.OnValidatePrincipal;
            options.Events.OnValidatePrincipal=async context=>
            {
                var config=context.HttpContext.RequestServices.GetRequiredService<IConfiguration>();
                var otp=context.Principal?.HasClaim(x=>x.Type==AdminSmsAuth.Claim)==true;
                if(!config.GetValue<bool>("AdminSms:Enabled")&&!otp)
                {await defaultValidation(context);return;}
                var auth=context.HttpContext.RequestServices.GetRequiredService<AdminSmsAuth>();
                if(!await auth.IsSessionAllowedAsync(context.Principal,context.HttpContext.RequestAborted))
                {context.RejectPrincipal();await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);return;}
                if(!otp)await defaultValidation(context);
                // OTP sessions already validate the live Identity role/security stamp/binding.
                // Periodic Identity principal regeneration would strip the OTP-specific claim.
            };
        });
    }
}
