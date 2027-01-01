using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.AccessControl;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Store.Data;
using Store.Services;
using Store.Services.Payments;

static void Check(bool condition,string label)
{
    if(!condition)throw new InvalidOperationException("FAIL: "+label);
    Console.WriteLine("PASS: "+label);
}
static void Reject(Action action,string label)
{
    try{action();}catch(InvalidOperationException ex) when(ex.Message.StartsWith("Persistent session keys:"))
    {Check(true,label);return;}
    throw new InvalidOperationException("FAIL: "+label);
}
if(!OperatingSystem.IsWindows())throw new InvalidOperationException("Windows-only disposable session checks.");
var source=Environment.GetEnvironmentVariable("KHATOON_SESSION_APP_ROOT")??throw new InvalidOperationException("Published disposable app required.");
if(!File.Exists(Path.Combine(source,"Store.dll")))throw new InvalidOperationException("Published Store.dll missing.");
var root=Path.Combine(Path.GetTempPath(),"KhatoonSessionChecks_"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
var releaseA=Path.Combine(root,"Releases","a","app");
var releaseB=Path.Combine(root,"Releases","b","app");
static void CopyDirectory(string from,string target)
{
    Directory.CreateDirectory(target);
    foreach(var file in Directory.EnumerateFiles(from))File.Copy(file,Path.Combine(target,Path.GetFileName(file)));
    foreach(var child in Directory.EnumerateDirectories(from))CopyDirectory(child,Path.Combine(target,Path.GetFileName(child)));
}
CopyDirectory(source,releaseA);CopyDirectory(source,releaseB);
var database="KhatoonSessionChecks_"+Guid.NewGuid().ToString("N");
var connection=$@"Server=(localdb)\MSSQLLocalDB;Database={database};Integrated Security=True;TrustServerCertificate=True";
var fixtureSigningKey=Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
var fixtureIntegrity=PaymentIntegrity.FromConfiguration(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{["Payments:Integrity:SigningKey"]=fixtureSigningKey}).Build())!;
var dbOptions=new DbContextOptionsBuilder<KhatoonDbContext>().UseSqlServer(connection).Options;
await using var setup=new KhatoonDbContext(dbOptions);
if(await setup.Database.CanConnectAsync())throw new InvalidOperationException("Disposable database already exists.");

const string appName="KhatoonEquipment.Store.Production.v1";
const string alternateName="KhatoonEquipment.Store.Production.other";
string Ring(string parent)
{
    var baseDirectory=Directory.CreateDirectory(Path.Combine(parent,"DataProtection"));
    var leaf=Directory.CreateDirectory(Path.Combine(baseDirectory.FullName,"Production"));
    using var current=WindowsIdentity.GetCurrent();
    var sids=new []{current.User!,new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid,null),new SecurityIdentifier(WellKnownSidType.LocalSystemSid,null)}.Distinct().ToArray();
    foreach(var directory in new[]{baseDirectory,leaf})
    {
        var acl=new DirectorySecurity();
        acl.SetOwner(current.User!);
        acl.SetAccessRuleProtection(true,false);
        foreach(var sid in sids)
            acl.AddAccessRule(new FileSystemAccessRule(sid,FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
        directory.SetAccessControl(acl);
    }
    return leaf.FullName;
}
var ring=Ring(root);var otherRing=Ring(Path.Combine(root,"other"));
var insecureParent=Directory.CreateDirectory(Path.Combine(root,"unsafe","DataProtection","Production")).FullName;
var plaintextRing=Ring(Path.Combine(root,"plaintext"));
File.WriteAllText(Path.Combine(plaintextRing,"key-"+Guid.NewGuid()+".xml"),"<key><masterKey>synthetic-invalid-no-secret</masterKey></key>");
var media=Directory.CreateDirectory(Path.Combine(root,"Media")).FullName;
var pfx=Path.Combine(root,"loopback.pfx");
var pfxPassword=Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
using var rsa=RSA.Create(2048);
var request=new CertificateRequest("CN=localhost",rsa,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
var san=new SubjectAlternativeNameBuilder();san.AddDnsName("localhost");san.AddIpAddress(IPAddress.Loopback);
request.CertificateExtensions.Add(san.Build());
using var certificate=request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5),DateTimeOffset.UtcNow.AddDays(1));
File.WriteAllBytes(pfx,certificate.Export(X509ContentType.Pfx,pfxPassword));
var thumbprint=certificate.Thumbprint;
WebApplicationBuilder Harness(string contentRoot,string? keyPath,string? discriminator,string env="Production")
{
    var builder=WebApplication.CreateBuilder(new WebApplicationOptions
    {
        ContentRootPath=contentRoot,EnvironmentName=env,ApplicationName=typeof(StoreAuthentication).Assembly.GetName().Name,
        Args=[]
    });
    builder.Configuration.Sources.Clear();
    builder.Configuration.AddInMemoryCollection(new Dictionary<string,string?>
    {
        [PersistentSessionKeys.PathKey]=keyPath,[PersistentSessionKeys.NameKey]=discriminator
    }.Where(x=>x.Value is not null));
    return builder;
}
string MintedValue(string setCookie)=>setCookie.Split(';',2)[0].Split('=',2)[1];
async Task<string> SignIn(IServiceProvider provider,string scheme,ClaimsPrincipal principal,AuthenticationProperties props)
{
    await using var scope=provider.CreateAsyncScope();
    var ctx=new DefaultHttpContext{RequestServices=scope.ServiceProvider};
    ctx.Request.Scheme="https";ctx.Request.Host=new HostString("localhost");
    ctx.Request.Path="/customer/verify";
    await ctx.SignInAsync(scheme,principal,props);
    var cookie=ctx.Response.Headers.SetCookie.Single();
    return cookie!;
}
HttpClient Client(Uri origin,string? value=null,string cookieName="Khatoon.Customer",CookieContainer? jar=null)
{
    jar??=new CookieContainer();
    if(value is not null)jar.SetCookies(origin,cookieName+"="+value+"; Path=/; Secure; HttpOnly");
    var handler=new HttpClientHandler
    {
        AllowAutoRedirect=false,CookieContainer=jar,
        ServerCertificateCustomValidationCallback=(_,cert,_,_)=>cert?.Thumbprint==thumbprint
    };
    return new HttpClient(handler){BaseAddress=origin,Timeout=TimeSpan.FromSeconds(15)};
}
static bool Redirects(HttpResponseMessage response,string path)
    =>(int)response.StatusCode is >=300 and <400&&
      (response.Headers.Location?.OriginalString.Contains(path,StringComparison.OrdinalIgnoreCase)??false);
async Task CheckPage(Uri origin,string cookie,string cookieName,string path,bool expected,string label)
{
    using var client=Client(origin,cookie,cookieName);
    using var response=await client.GetAsync(path);
    Check(expected?response.StatusCode==HttpStatusCode.OK:Redirects(response,path.StartsWith("/admin")?"/account/login":"/customer/login"),label);
}
async Task<ChildStore> Start(string release,string path,string name)
{
    var listener=new TcpListener(IPAddress.Loopback,0);listener.Start();
    var port=((IPEndPoint)listener.LocalEndpoint).Port;listener.Stop();
    var origin=new Uri($"https://127.0.0.1:{port}");
    var psi=new ProcessStartInfo("dotnet")
    {
        WorkingDirectory=release,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true
    };
    psi.ArgumentList.Add(Path.Combine(release,"Store.dll"));
    psi.ArgumentList.Add("--contentRoot");psi.ArgumentList.Add(release);
    psi.ArgumentList.Add("--urls");psi.ArgumentList.Add(origin.ToString().TrimEnd('/'));
    foreach(var key in psi.Environment.Keys.Where(k=>k.StartsWith("CustomerAuth__",StringComparison.OrdinalIgnoreCase)||
        k.StartsWith("AdminBootstrap__",StringComparison.OrdinalIgnoreCase)||k.StartsWith("DataProtection__",StringComparison.OrdinalIgnoreCase)||k.StartsWith("Payments__",StringComparison.OrdinalIgnoreCase)).ToArray())
        psi.Environment.Remove(key);
    foreach(var pair in new Dictionary<string,string>
    {
        ["ASPNETCORE_ENVIRONMENT"]="Production",["DOTNET_ENVIRONMENT"]="Production",
        ["ConnectionStrings__KhatoonEquipmentDb"]=connection,
        ["Media__StoragePath"]=media,["CustomerAuth__Provider"]="Disabled",["Orders__EnableRehearsal"]="false",
        ["Catalog__SeedDemoData"]="false",["Database__ApplyPendingMigrations"]="false",["Storefront__IndexingEnabled"]="false",
        ["Payments__EnableNewCheckout"]="false",["Payments__EnableReconciliation"]="false",
        ["Payments__Integrity__SigningKey"]=fixtureSigningKey,
        ["DataProtection__KeyRingPath"]=path,["DataProtection__ApplicationName"]=name,
        ["ASPNETCORE_Kestrel__Certificates__Default__Path"]=pfx,["ASPNETCORE_Kestrel__Certificates__Default__Password"]=pfxPassword
    })psi.Environment[pair.Key]=pair.Value;
    var child=new ChildStore(psi,origin);
    try
    {
        using var client=Client(origin);
        for(int i=0;i<60;i++)
        {
            if(child.Process.HasExited)throw new InvalidOperationException("Disposable Store exited: "+child.SafeDiagnostic());
            try{using var response=await client.GetAsync("/robots.txt");if(response.IsSuccessStatusCode)return child;}
            catch(HttpRequestException){}
            await Task.Delay(500);
        }
        throw new InvalidOperationException("Disposable Store readiness timeout: "+child.SafeDiagnostic());
    }
    catch{await child.DisposeAsync();throw;}
}
try
{
    var legacy=Harness(releaseA,null,null);
    Check(PersistentSessionKeys.Configure(legacy.Services,legacy.Configuration,legacy.Environment) is null,"legacy absent config preserves framework key selection");
    var partial=Harness(releaseA,ring,null);
    Reject(()=>PersistentSessionKeys.Configure(partial.Services,partial.Configuration,partial.Environment),"partial configuration fails closed");
    var wrongEnvironment=Harness(releaseA,ring,appName,"Development");
    Reject(()=>PersistentSessionKeys.Configure(wrongEnvironment.Services,wrongEnvironment.Configuration,wrongEnvironment.Environment),"production ring/name cannot be used in development");
    var badPath=Harness(releaseA,Path.Combine(releaseA,"DataProtection","Production"),appName);
    Reject(()=>PersistentSessionKeys.Configure(badPath.Services,badPath.Configuration,badPath.Environment),"release-local path rejected");
    var insecure=Harness(releaseA,insecureParent,appName);
    Reject(()=>PersistentSessionKeys.Configure(insecure.Services,insecure.Configuration,insecure.Environment),"inherited/insecure ACL rejected");
    var plaintext=Harness(releaseA,plaintextRing,appName);
    Reject(()=>PersistentSessionKeys.Configure(plaintext.Services,plaintext.Configuration,plaintext.Environment),"unencrypted XML rejected without exposing contents");

    var harness=Harness(releaseA,ring,appName);
    var persistent=PersistentSessionKeys.Configure(harness.Services,harness.Configuration,harness.Environment)!;
    harness.Services.AddDbContext<KhatoonDbContext>(o=>o.UseSqlServer(connection));
    harness.Services.AddStoreAuthentication(harness.Environment);
    await using var host=harness.Build();
    persistent.VerifyPersistence(host.Services);
    Check(Directory.EnumerateFiles(ring,"key-*.xml").Any(),"DPAPI key ring persisted and independently readable");
    var options=host.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(CustomerPhoneAuth.Scheme);
    Check(options.Cookie.Name=="Khatoon.Customer"&&options.Cookie.HttpOnly&&options.Cookie.SecurePolicy==CookieSecurePolicy.Always&&
        options.Cookie.SameSite==SameSiteMode.Lax&&!options.SlidingExpiration&&options.ExpireTimeSpan==TimeSpan.FromDays(7),"actual customer cookie settings unchanged");
    await setup.Database.MigrateAsync();
    var customer=new Customer {Phone="+989120000001",IsActive=true};
    setup.Customers.Add(customer);await setup.SaveChangesAsync();
    ClaimsPrincipal CustomerPrincipal()=>new(new ClaimsIdentity(new[]{new Claim(CustomerPhoneAuth.CustomerClaim,customer.Id.ToString(System.Globalization.CultureInfo.InvariantCulture))},CustomerPhoneAuth.Scheme));
    var issued=await SignIn(host.Services,CustomerPhoneAuth.Scheme,CustomerPrincipal(),new AuthenticationProperties{IsPersistent=true});
    Check(issued.Contains("expires=",StringComparison.OrdinalIgnoreCase)&&issued.Contains("; secure",StringComparison.OrdinalIgnoreCase)&&
        issued.Contains("; httponly",StringComparison.OrdinalIgnoreCase)&&issued.Contains("samesite=lax",StringComparison.OrdinalIgnoreCase),"actual cookie handler issues persistent secure cookie");
    var customerCookie=MintedValue(issued);
    var issuedTicket=options.TicketDataFormat.Unprotect(customerCookie);
    Check(issuedTicket is not null&&issuedTicket.Properties.IsPersistent&&
        issuedTicket.Properties.ExpiresUtc-issuedTicket.Properties.IssuedUtc==TimeSpan.FromDays(7),"ticket remains persistent for exactly seven days");
    var expired=await SignIn(host.Services,CustomerPhoneAuth.Scheme,CustomerPrincipal(),new AuthenticationProperties
    {IsPersistent=true,IssuedUtc=DateTimeOffset.UtcNow.AddDays(-8),ExpiresUtc=DateTimeOffset.UtcNow.AddDays(-1)});
    string adminCookie;long adminId;
    await using(var adminScope=host.Services.CreateAsyncScope())
    {
        var users=adminScope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
        var roles=adminScope.ServiceProvider.GetRequiredService<RoleManager<AdminRole>>();
        var admin=new AdminUser{Email="session-ci@example.invalid",UserName="session-ci@example.invalid",EmailConfirmed=true};
        Check((await roles.CreateAsync(new AdminRole{Name="Administrator"})).Succeeded,"disposable administrator role seeded");
        Check((await users.CreateAsync(admin)).Succeeded&&(await users.AddToRoleAsync(admin,"Administrator")).Succeeded,"disposable administrator seeded");
        adminId=admin.Id;
        var principal=await adminScope.ServiceProvider.GetRequiredService<SignInManager<AdminUser>>().CreateUserPrincipalAsync(admin);
        adminCookie=MintedValue(await SignIn(host.Services,IdentityConstants.ApplicationScheme,principal,new AuthenticationProperties{IsPersistent=true}));
    }
    var foreign=new Customer{Phone="+989120000002",IsActive=true};
    setup.Customers.Add(foreign);await setup.SaveChangesAsync();
    var foreignPrincipal=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim(CustomerPhoneAuth.CustomerClaim,foreign.Id.ToString(System.Globalization.CultureInfo.InvariantCulture))},CustomerPhoneAuth.Scheme));
    var foreignCookie=MintedValue(await SignIn(host.Services,CustomerPhoneAuth.Scheme,foreignPrincipal,new AuthenticationProperties{IsPersistent=true}));
    var shipment=await FulfillmentHttpChecks.SeedAsync(setup,customer,adminId,fixtureIntegrity);
    await using(var first=await Start(releaseA,ring,appName))
    {
        await CheckPage(first.Origin,customerCookie,"Khatoon.Customer","/customer/orders",true,"actual first Store process accepts persistent customer cookie");
        await CheckPage(first.Origin,adminCookie,"Khatoon.Admin","/admin/orders",true,"actual admin session remains separate and valid");
        using var fulfillmentAdmin=Client(first.Origin,adminCookie,"Khatoon.Admin");
        using var fulfillmentOwner=Client(first.Origin,customerCookie);
        using var fulfillmentOther=Client(first.Origin,foreignCookie);
        using var fulfillmentGuest=Client(first.Origin);
        await FulfillmentHttpChecks.RunAsync(setup,shipment,fulfillmentAdmin,fulfillmentOwner,fulfillmentOther,fulfillmentGuest);
    }
    await using(var restarted=await Start(releaseA,ring,appName))
        await CheckPage(restarted.Origin,customerCookie,"Khatoon.Customer","/customer/orders",true,"actual process restart and new client cookie jar retain session");
    await using(var upgraded=await Start(releaseB,ring,appName))
    {
        await CheckPage(upgraded.Origin,customerCookie,"Khatoon.Customer","/customer/orders",true,"same cookie accepted by different release content root and process");
        await CheckPage(upgraded.Origin,adminCookie,"Khatoon.Admin","/admin/orders",true,"admin cookie survives release independently");
        await CheckPage(upgraded.Origin,customerCookie,"Khatoon.Customer","/admin/orders",false,"customer session cannot access administrator pages");
        await CheckPage(upgraded.Origin,adminCookie,"Khatoon.Admin","/customer/orders",false,"administrator session cannot access customer pages");
        await CheckPage(upgraded.Origin,customerCookie,"Khatoon.Admin","/admin/orders",false,"renamed customer ticket cannot be treated as admin cookie");
        await CheckPage(upgraded.Origin,adminCookie,"Khatoon.Customer","/customer/orders",false,"renamed admin ticket cannot be treated as customer cookie");
        await CheckPage(upgraded.Origin,MintedValue(expired),"Khatoon.Customer","/customer/orders",false,"expired ticket rejected after restart");
        var jar=new CookieContainer();
        using var client=Client(upgraded.Origin,customerCookie,jar:jar);
        using var logoutGet=await client.GetAsync("/customer/logout");
        using var page=await client.GetAsync("/customer/orders");
        Check(page.StatusCode==HttpStatusCode.OK,"GET logout does not sign out");
        var html=await page.Content.ReadAsStringAsync();
        var token=Regex.Match(html,@"name=""__RequestVerificationToken""[^>]*value=""([^""]+)""");
        Check(token.Success,"actual page supplies antiforgery token for logout");
        using var logout=await client.PostAsync("/customer/logout",new FormUrlEncodedContent(new Dictionary<string,string>{{"__RequestVerificationToken",WebUtility.HtmlDecode(token.Groups[1].Value)}}));
        Check(Redirects(logout,"/customer/login"),"actual POST logout redirects to login");
        using var afterLogout=await client.GetAsync("/customer/orders");
        Check(Redirects(afterLogout,"/customer/login"),"logout clears client cookie");
    }
    await using(var wrongRing=await Start(releaseB,otherRing,appName))
        await CheckPage(wrongRing.Origin,customerCookie,"Khatoon.Customer","/customer/orders",false,"different ring cannot decrypt old cookie");
    await using(var wrongName=await Start(releaseB,ring,alternateName))
        await CheckPage(wrongName.Origin,customerCookie,"Khatoon.Customer","/customer/orders",false,"different application discriminator cannot decrypt old cookie");
    customer=await setup.Customers.SingleAsync(x=>x.Id==customer.Id);
    customer.IsActive=false;await setup.SaveChangesAsync();
    await using(var inactive=await Start(releaseB,ring,appName))
        await CheckPage(inactive.Origin,customerCookie,"Khatoon.Customer","/customer/orders",false,"actual customer principal check rejects inactive account despite valid ticket");
    Console.WriteLine("All 010-B persistent session tests passed (disposable Windows LocalDB, actual Store processes, no OTP or SMS).");
}
finally
{
    await setup.Database.EnsureDeletedAsync();
    try{Directory.Delete(root,true);}catch(IOException){}catch(UnauthorizedAccessException){}
}

sealed class ChildStore:IAsyncDisposable
{
    public Process Process {get;}
    public Uri Origin {get;}
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> errors=new();
    public ChildStore(ProcessStartInfo psi,Uri origin)
    {
        Origin=origin;Process=new Process{StartInfo=psi};
        Process.OutputDataReceived+=Collect;Process.ErrorDataReceived+=Collect;
        if(!Process.Start())throw new InvalidOperationException("Disposable Store did not start.");
        Process.BeginOutputReadLine();Process.BeginErrorReadLine();
    }
    private void Collect(object sender,DataReceivedEventArgs args)
    {
        if(args.Data is not string line)return;
        // No key XML, tokens, cookies, connection strings or logs are emitted.
        if(line.Contains("Persistent session keys:"))errors.Enqueue("persistent key preflight failed");
        else if(line.Contains("Exception")&&line.Contains(':'))errors.Enqueue(line.Split(':',2)[0]);
        while(errors.Count>10)errors.TryDequeue(out _);
    }
    public string SafeDiagnostic()=>string.Join("; ",errors);
    public async ValueTask DisposeAsync()
    {
        try{if(!Process.HasExited)Process.Kill(true);await Process.WaitForExitAsync();}
        finally{Process.Dispose();}
    }
}
