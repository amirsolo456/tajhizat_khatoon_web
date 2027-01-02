using Store;
using Store.Data;
using Store.Services;
using Store.Services.Payments;
using Store.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using System.Threading.RateLimiting;

// Local operator command only: no web route, migrations, writes, OTP, or
// payment transport. Review the exact exported IRR data against business records
// before approving its digest in separate protected production configuration.
if(args.Length==1&&args[0]=="--review-payment-prices")
{
    var cli=WebApplication.CreateBuilder(Array.Empty<string>());
    var options=new DbContextOptionsBuilder<KhatoonDbContext>()
        .UseSqlServer(cli.Configuration.GetConnectionString("KhatoonEquipmentDb")).Options;
    await using var db=new KhatoonDbContext(options);
    if((await db.Database.GetPendingMigrationsAsync()).Any())
        throw new InvalidOperationException("Review requires the exact current database schema.");
    await using var transaction=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
    var review=await ApprovedPricePolicy.CaptureAsync(db,CancellationToken.None);
    await transaction.CommitAsync();
    Console.WriteLine(System.Text.Encoding.UTF8.GetString(review.Document));
    Console.WriteLine("APPROVED_PRICING_DIGEST="+review.Digest);
    return;
}

if(args.Length==4&&args[0]=="--prepare-payment-pilot"&&long.TryParse(args[1],out var pilotCustomer)
    &&long.TryParse(args[2],out var pilotAdmin)&&long.TryParse(args[3],out var pilotCategory))
{
    var cli=WebApplication.CreateBuilder(Array.Empty<string>());
    if(cli.Configuration.GetValue<bool>("Payments:EnableNewCheckout")||cli.Configuration.GetValue<bool>("Payments:EnableReconciliation"))
        throw new InvalidOperationException("Disable both payment gates before preparing a test fixture.");
    var dbOptions=new DbContextOptionsBuilder<KhatoonDbContext>()
        .UseSqlServer(cli.Configuration.GetConnectionString("KhatoonEquipmentDb")).Options;
    await using var db=new KhatoonDbContext(dbOptions);
    var pilot=await PaymentPilotSeeder.PrepareAsync(db,cli.Environment,pilotCustomer,pilotAdmin,pilotCategory,CancellationToken.None);
    Console.WriteLine(System.Text.Json.JsonSerializer.Serialize(pilot));
    return;
}

var builder = WebApplication.CreateBuilder(args);
// Hosting request logs include query strings (gateway authority). Disable info-level request logging.
builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics",LogLevel.Warning);
var persistentSessionKeys=PersistentSessionKeys.Configure(builder.Services,builder.Configuration,builder.Environment);
builder.Services.AddHttpContextAccessor();
builder.Services.AddRazorPages(options => options.Conventions.AuthorizeFolder("/Admin", "AdminOnly"))
    .AddMvcOptions(options =>
    {
        var messages = options.ModelBindingMessageProvider;
        messages.SetAttemptedValueIsInvalidAccessor((_, _) => "مقدار واردشده معتبر نیست.");
        messages.SetValueMustBeANumberAccessor(_ => "مقدار باید عدد باشد.");
        messages.SetValueMustNotBeNullAccessor(_ => "وارد کردن مقدار ضروری است.");
        messages.SetMissingBindRequiredValueAccessor(_ => "وارد کردن مقدار ضروری است.");
        messages.SetUnknownValueIsInvalidAccessor(_ => "مقدار واردشده معتبر نیست.");
        messages.SetNonPropertyAttemptedValueIsInvalidAccessor(_ => "مقدار واردشده معتبر نیست.");
        messages.SetNonPropertyUnknownValueIsInvalidAccessor(() => "مقدار واردشده معتبر نیست.");
        messages.SetNonPropertyValueMustBeANumberAccessor(() => "مقدار باید عدد باشد.");
    });
builder.Services.AddDbContext<KhatoonDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("KhatoonEquipmentDb")));
builder.Services.AddStoreAuthentication(builder.Environment);
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("store-readiness",context=>RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString()??"unknown",
        _=>new FixedWindowRateLimiterOptions{PermitLimit=30,Window=TimeSpan.FromMinutes(1),QueueLimit=0,AutoReplenishment=true}));
    options.AddPolicy("customer-otp",context=>HttpMethods.IsPost(context.Request.Method)
        ?RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString()??"unknown",
            _=>new FixedWindowRateLimiterOptions{PermitLimit=20,Window=TimeSpan.FromMinutes(1),QueueLimit=0,AutoReplenishment=true})
        :RateLimitPartition.GetNoLimiter("customer-read"));
    options.AddPolicy("customer-review",context=>HttpMethods.IsPost(context.Request.Method)
        ?RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString()??"unknown",
            _=>new FixedWindowRateLimiterOptions{PermitLimit=30,Window=TimeSpan.FromMinutes(1),QueueLimit=0,AutoReplenishment=true})
        :RateLimitPartition.GetNoLimiter("review-read"));
    options.AddPolicy("payment-start",context=>RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString()??"unknown",
        _=>new FixedWindowRateLimiterOptions{PermitLimit=8,Window=TimeSpan.FromMinutes(1),QueueLimit=0,AutoReplenishment=true}));
    options.AddPolicy("payment-callback",context=>RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString()??"unknown",
        _=>new FixedWindowRateLimiterOptions{PermitLimit=40,Window=TimeSpan.FromMinutes(1),QueueLimit=0,AutoReplenishment=true}));
    options.AddPolicy("admin-login", context =>
        HttpMethods.IsPost(context.Request.Method)
            ? RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 20,
                    Window = TimeSpan.FromMinutes(5),
                    QueueLimit = 0,
                    AutoReplenishment = true
                })
            : RateLimitPartition.GetNoLimiter("read"));
});
builder.Services.AddScoped<ICatalog, EfCatalog>();
builder.Services.AddScoped<CatalogAdminService>();
builder.Services.AddScoped<CatalogMetadataService>();
builder.Services.AddScoped<VariantAttributesService>();
builder.Services.AddScoped<VariantAdminService>();
builder.Services.AddScoped<PriceTierAdminService>();
builder.Services.AddScoped<PricingService>();
builder.Services.AddScoped<InventoryService>();
builder.Services.AddScoped<StockPurchaseService>();
builder.Services.AddScoped<WarehouseAdminService>();
builder.Services.AddScoped<InventoryQueryService>();
builder.Services.AddSingleton<MediaStorage>();
builder.Services.AddScoped<CatalogMediaService>();
builder.Services.AddScoped<StoreBrandingService>();
builder.Services.AddScoped<PublicInformationService>();
builder.Services.AddScoped<StorefrontSitemap>();
builder.Services.AddSingleton<IVideoStorage,VideoStorage>();
builder.Services.AddScoped<ProductVideoService>();
builder.Services.AddSingleton<ICustomerOtpSender>(services=>
{
    var config=services.GetRequiredService<IConfiguration>();
    var environment=services.GetRequiredService<IWebHostEnvironment>();
    return config["CustomerAuth:Provider"]=="Kavenegar"
        ?KavenegarCustomerOtpSender.Create(config,environment)
        :new DevelopmentCustomerOtpSender(config,environment);
});
builder.Services.AddScoped<CustomerPhoneAuth>();
builder.Services.AddScoped<CustomerDisplayNameService>();
builder.Services.AddScoped<ProductReviewService>();
builder.Services.AddScoped<CartSession>();
builder.Services.AddScoped<CartService>();
builder.Services.AddScoped<CustomerAddressService>();
builder.Services.AddScoped<CartPriceReview>();
builder.Services.AddScoped<OrderSettingsService>();
builder.Services.AddScoped<DeliveryMethodService>();
builder.Services.AddScoped<DeliveryQuoteService>();
builder.Services.AddSingleton(sp=>PaymentRuntime.Read(sp.GetRequiredService<IConfiguration>(),sp.GetRequiredService<IWebHostEnvironment>(),sp.GetRequiredService<ILoggerFactory>()));
builder.Services.AddScoped<LiveCheckoutService>();
builder.Services.AddScoped<LivePaymentOperations>();
builder.Services.AddScoped<LivePaymentCustomerActions>();
builder.Services.AddScoped<PaymentReviewAdminService>();
builder.Services.AddScoped<LivePaymentReviewOperations>();
builder.Services.AddHostedService<LivePaymentWorker>();
builder.Services.AddScoped<OrderRehearsalPolicy>();
builder.Services.AddScoped<OrderCheckoutToken>();
builder.Services.AddScoped<OrderService>();
builder.Services.AddScoped<OrderLifecycleService>();
builder.Services.AddScoped<OrderAdminService>();
builder.Services.AddScoped(sp=>new OrderFulfillmentService(sp.GetRequiredService<KhatoonDbContext>(),TimeProvider.System,sp.GetRequiredService<PaymentRuntime>()));
builder.Services.AddScoped<CustomerOrderService>();
builder.Services.AddHostedService<OrderExpiryWorker>();
builder.Services.AddSingleton<StorefrontPublishing>();
builder.Services.AddSingleton<StoreReadiness>();
var app = builder.Build();
_ = app.Services.GetRequiredService<PaymentRuntime>(); // Validate active settings before accepting requests.
persistentSessionKeys?.VerifyPersistence(app.Services);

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
        if (migrations.Any() && pending.Any() &&
            !builder.Configuration.GetValue<bool>("Database:ApplyPendingMigrations"))
            throw new InvalidOperationException("Pending migrations on an existing database. Back up and test on a restored copy, then apply explicitly. See docs/deployment/MIGRATION_SAFETY.md.");
    }
    await db.Database.MigrateAsync();
    if (builder.Configuration.GetValue<bool>("Catalog:SeedDemoData"))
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
        if (!await roles.RoleExistsAsync("Administrator"))
        {
            var roleResult = await roles.CreateAsync(new AdminRole { Name = "Administrator" });
            if (!roleResult.Succeeded)
                throw new InvalidOperationException("Administrator role could not be created.");
        }
        var user = await users.FindByEmailAsync(email);
        if (user is null)
        {
            user = new AdminUser { UserName = email, Email = email, EmailConfirmed = true };
            var result = await users.CreateAsync(user, password);
            if (!result.Succeeded) throw new InvalidOperationException(string.Join("; ", result.Errors.Select(x => x.Description)));
            var assignment = await users.AddToRoleAsync(user, "Administrator");
            if (!assignment.Succeeded)
            {
                // A failed assignment must not be reported as a successful bootstrap.
                throw new InvalidOperationException("Administrator role assignment failed. Review the bootstrap account before retrying.");
            }
        }
        else if (!await users.IsInRoleAsync(user, "Administrator"))
        {
            throw new InvalidOperationException("The bootstrap account exists but is not an administrator. Review it manually; existing accounts are never elevated automatically.");
        }
    }
}

// Controlled client errors even in Development; exception details remain in protected server logs.
app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
    context.Response.ContentType = "text/plain; charset=utf-8";
    await context.Response.WriteAsync("خطای موقت در پردازش درخواست. لطفاً بعداً دوباره تلاش کنید.");
}));
app.Use(async (context,next)=>
{
    context.Response.OnStarting(()=>
    {
        var headers=context.Response.Headers;
        if(context.Request.Path.Value?.Contains(PaymentPilot.Prefix,StringComparison.OrdinalIgnoreCase)==true)
        {headers["Cache-Control"]="private, no-store";headers["X-Robots-Tag"]="noindex,nofollow";}
        headers["X-Content-Type-Options"]="nosniff";
        var paymentPath=context.Request.Path.StartsWithSegments("/payments");
        // Callback query strings can contain payment authorities. Preserve the
        // endpoint privacy policy on same-origin receipt redirects too, and
        // apply it even when authorization short-circuits the endpoint.
        headers["Referrer-Policy"]=paymentPath?"no-referrer":"strict-origin-when-cross-origin";
        if(context.Request.Path.StartsWithSegments("/api"))
            headers["X-Robots-Tag"]="noindex,nofollow";
        if(context.Request.Path.StartsWithSegments("/health"))
        {
            headers["Cache-Control"]="no-store";
            headers["X-Robots-Tag"]="noindex,nofollow";
        }
        if(context.Request.Path.StartsWithSegments("/admin")||context.Request.Path.StartsWithSegments("/account")||context.Request.Path.StartsWithSegments("/customer")||context.Request.Path.StartsWithSegments("/cart")||paymentPath)
        {
            headers["Cache-Control"]="private, no-store";
            headers["X-Robots-Tag"]="noindex,nofollow";
            headers["X-Frame-Options"]="DENY";
            // Only customer-facing pages carrying the shared trust seal may load its image.
            var trustSealImageOrigin = context.Request.Path.StartsWithSegments("/customer") || context.Request.Path.StartsWithSegments("/cart")
                ? " https://trustseal.enamad.ir" : "";
            headers["Content-Security-Policy"]=$"default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:{trustSealImageOrigin}; media-src 'self'; font-src 'self'; object-src 'none'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
        }
        if(context.Request.Path.StartsWithSegments("/account"))
        {
            headers["Cache-Control"]="private, no-store, no-cache, max-age=0, must-revalidate";
            headers["Pragma"]="no-cache";headers["Expires"]="0";
        }
        // Product forms contain antiforgery tokens; cart/account counts personalize public HTML.
        if(!context.Request.Path.StartsWithSegments("/account")&&context.Response.ContentType?.StartsWith("text/html",StringComparison.OrdinalIgnoreCase)==true&&
            (context.Request.Path=="/"||context.Request.Path.StartsWithSegments("/product")||context.Request.Cookies.ContainsKey(CartSession.CookieName)||context.Request.Cookies.ContainsKey("Khatoon.Customer")))
            headers["Cache-Control"]="private, no-store";
        return Task.CompletedTask;
    });
    await next();
});
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}
app.UseStatusCodePages(async status=>
{
    var response=status.HttpContext.Response;
    response.ContentType="text/plain; charset=utf-8";
    var message=response.StatusCode switch
    {
        400=>"درخواست نامعتبر است.",401=>"ابتدا وارد حساب شوید.",403=>"دسترسی محدود است.",404=>"صفحه یا فایل پیدا نشد.",
        429=>"تعداد درخواست‌ها بیش از حد مجاز است؛ کمی صبر کنید.",_=>"درخواست انجام نشد."
    };
    await response.WriteAsync(message);
});
app.UseRouting();
app.UseRateLimiter();
var storeContentTypes = new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider();
storeContentTypes.Mappings[".webmanifest"] = "application/manifest+json";
app.UseStaticFiles(new StaticFileOptions
{
    ContentTypeProvider = storeContentTypes,
    OnPrepareResponse = context =>
    {
        if(context.Context.Request.Path == "/sw.js")
            context.Context.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
    }
});
app.UseAuthentication();
// Razor forms must generate and validate antiforgery tokens under the same
// identity. The storefront header can show a customer cookie independently of
// the default administrator scheme; using that default principal on an
// anonymous product page produces a token that CustomerOnly POST rejects.
// Scope the customer principal to storefront Razor pages only. Admin/account
// pages keep Identity; explicit authorization policies and API/media/payment
// endpoints retain their existing scheme checks.
app.Use(async (context,next)=>
{
    var page=context.GetEndpoint()?.Metadata.GetMetadata<Microsoft.AspNetCore.Mvc.RazorPages.PageActionDescriptor>()?.ViewEnginePath;
    if(page is not null &&
        !page.Equals("/Admin",StringComparison.OrdinalIgnoreCase)&&!page.StartsWith("/Admin/",StringComparison.OrdinalIgnoreCase)&&
        !page.Equals("/Account",StringComparison.OrdinalIgnoreCase)&&!page.StartsWith("/Account/",StringComparison.OrdinalIgnoreCase))
    {
        var customer=await context.AuthenticateAsync(CustomerPhoneAuth.Scheme);
        context.User=customer.Succeeded&&customer.Principal is not null
            ?customer.Principal:new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity());
    }
    await next();
});
app.UseAuthorization();
app.MapRazorPages();
app.MapGet("/10830197.txt",(HttpContext context,IWebHostEnvironment environment,CancellationToken ct)=>PublicValidationFile.ReadAsync(context,environment,ct));
app.MapGet("/health/live",()=>Results.Text("live","text/plain; charset=utf-8"));
app.MapGet("/health/ready",async (StoreReadiness readiness,CancellationToken ct)=>
    await readiness.CheckAsync(ct)?Results.Text("ready","text/plain; charset=utf-8"):
        Results.Text("unavailable","text/plain; charset=utf-8",statusCode:StatusCodes.Status503ServiceUnavailable))
    .RequireRateLimiting("store-readiness");
LivePaymentEndpoints.Map(app);
static async Task<IResult> DeliverMedia(string reference, bool admin, CatalogMediaService catalogMedia, MediaStorage media, HttpContext context, CancellationToken ct)
{
    if (!await catalogMedia.IsVisibleAsync(reference,admin,ct)) return Results.NotFound();
    var stream=media.Open(reference);if(stream is null)return Results.NotFound();
    context.Response.Headers["X-Content-Type-Options"]="nosniff";
    // Revalidate visibility after a product is unpublished; private previews are never cached.
    context.Response.Headers["Cache-Control"]=admin?"private, no-store":"public, max-age=60, must-revalidate";
    return Results.File(stream,"image/webp",enableRangeProcessing:false);
}
app.MapGet("/media/{reference}", (string reference,CatalogMediaService c,MediaStorage m,HttpContext h,CancellationToken ct)=>DeliverMedia(reference,false,c,m,h,ct));
app.MapGet("/admin/media/file/{reference}", (string reference,CatalogMediaService c,MediaStorage m,HttpContext h,CancellationToken ct)=>DeliverMedia(reference,true,c,m,h,ct)).RequireAuthorization("AdminOnly");
static async Task<IResult> DeliverVideo(string reference,bool admin,ProductVideoService videos,IVideoStorage storage,HttpContext context,CancellationToken ct)
{
    if(!await videos.IsVisibleAsync(reference,admin,ct))return Results.NotFound();
    var stream=storage.Open(reference);if(stream is null)return Results.NotFound();
    context.Response.Headers["X-Content-Type-Options"]="nosniff";
    context.Response.Headers["Cache-Control"]=admin?"private, no-store":"public, max-age=60, must-revalidate";
    var movie=reference.EndsWith(".mp4",StringComparison.Ordinal);
    return Results.File(stream,movie?"video/mp4":"image/png",enableRangeProcessing:movie);
}
app.MapGet("/media/video/{reference}",(string reference,ProductVideoService v,IVideoStorage s,HttpContext h,CancellationToken ct)=>DeliverVideo(reference,false,v,s,h,ct));
app.MapGet("/admin/media/video-file/{reference}",(string reference,ProductVideoService v,IVideoStorage s,HttpContext h,CancellationToken ct)=>DeliverVideo(reference,true,v,s,h,ct)).RequireAuthorization("AdminOnly");
app.MapGet("/robots.txt", (StorefrontPublishing publishing, HttpContext context) =>
{
    context.Response.Headers.CacheControl="no-store";
    return Results.Text(publishing.RobotsText(), "text/plain; charset=utf-8");
});
app.MapGet("/sitemap.xml", async (StorefrontPublishing publishing, StorefrontSitemap sitemap, HttpContext context, CancellationToken ct) =>
{
    context.Response.Headers.CacheControl="no-store";
    if(!publishing.IndexingEnabled)
    {
        context.Response.Headers["X-Robots-Tag"]="noindex,nofollow";
        return Results.NotFound();
    }
    var xml=await sitemap.ReadAsync(ct);
    if(xml is null) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    return Results.Text(xml, "application/xml; charset=utf-8");
});
var api = app.MapGroup("/api/catalog");
api.MapGet("/", async (ICatalog catalog, HttpContext context, string? q, int? page, int? pageSize, CancellationToken cancellationToken) =>
{
    var result = await catalog.SearchPageAsync(q, page: page ?? 1, pageSize: pageSize ?? 24,
        cancellationToken: cancellationToken);
    context.Response.Headers["X-Total-Count"] = result.TotalCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
    context.Response.Headers["X-Page"] = result.Page.ToString(System.Globalization.CultureInfo.InvariantCulture);
    return Results.Ok(result.Items);
});
api.MapGet("/{slug}", async (string slug, ICatalog catalog, CancellationToken cancellationToken) =>
    await catalog.FindAsync(slug, cancellationToken) is Store.Product p ? Results.Ok(p) : Results.NotFound());
api.MapGet("/{slug}/quote", async (string slug,long? variantId,int? quantity,ICatalog catalog,CancellationToken ct) =>
{
    var product=await catalog.FindAsync(slug,ct);if(product is null)return Results.NotFound();
    var variant=variantId.HasValue?product.Variants?.SingleOrDefault(v=>v.Id==variantId):product.Variants?.FirstOrDefault();
    if(variant is null)return Results.NotFound();
    if(quantity is int requested&&requested<variant.MinimumOrderQuantity)return Results.BadRequest("حداقل تعداد سفارش: "+CatalogRules.PersianDigits(variant.MinimumOrderQuantity.ToString(System.Globalization.CultureInfo.InvariantCulture)));
    try{return Results.Ok(PricingService.Quote(variant,quantity??variant.MinimumOrderQuantity));}
    catch(ArgumentOutOfRangeException){return Results.BadRequest("تعداد سفارش معتبر نیست.");}
    catch(OverflowException){return Results.BadRequest("مبلغ کل خارج از محدوده مجاز است.");}
});
app.Run();
