using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Store.Services;

/// <summary>Kavenegar Verify/Lookup adapter. Registration is explicit; never falls back to test OTPs.</summary>
public sealed partial class KavenegarCustomerOtpSender : ICustomerOtpSender, IDisposable
{
    private readonly IConfiguration config;
    private readonly IWebHostEnvironment environment;
    private readonly HttpClient client;

    // The provider requires its API key in the path. Do not use a client with URI logging,
    // automatic redirects, request/response body logging, retries, or custom TLS bypasses.
    public static KavenegarCustomerOtpSender Create(IConfiguration config,IWebHostEnvironment environment) =>
        new(config,environment,new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect=false,
            UseCookies=false,
            ActivityHeadersPropagator=null,
            ConnectTimeout=TimeSpan.FromSeconds(4),
            PooledConnectionLifetime=TimeSpan.FromMinutes(5),
            MaxConnectionsPerServer=16
        })
        {
            Timeout=TimeSpan.FromSeconds(8),
            MaxResponseContentBufferSize=32*1024
        });

    // A fake transport may be supplied by the isolated regression executable. No
    // service URL/handler is configurable from appsettings or from user input.
    public KavenegarCustomerOtpSender(IConfiguration config,IWebHostEnvironment environment,HttpClient client)
    {
        this.config=config;
        this.environment=environment;
        this.client=client;
    }

    [GeneratedRegex(@"\A[A-Za-z0-9+/_=-]{16,256}\z",RegexOptions.CultureInvariant)]
    private static partial Regex ApiKeyPattern();
    [GeneratedRegex(@"\A[A-Za-z0-9-]{1,100}\z",RegexOptions.CultureInvariant)]
    private static partial Regex TemplatePattern();

    private const string Prefix="CustomerAuth:Kavenegar:";
    private bool Settings(out string apiKey,out string template,out string? testRecipient)
    {
        apiKey=config[Prefix+"ApiKey"]??"";
        template=config[Prefix+"Template"]??"";
        var testPhone=config[Prefix+"TestRecipient"];
        testRecipient=string.IsNullOrEmpty(testPhone)?null:CustomerPhone.Normalize(testPhone);
        // Require an explicit provider, owner-confirmed template approval, and either
        // one privately configured smoke-test recipient OR explicitly enabled public SMS.
        if(!environment.IsProduction()||config["CustomerAuth:Provider"]!="Kavenegar"
            ||!bool.TryParse(config[Prefix+"TemplateApproved"],out var approved)||!approved
            ||!ApiKeyPattern().IsMatch(apiKey)||!TemplatePattern().IsMatch(template))
            return false;
        var publicFlag=config[Prefix+"PublicEnabled"];
        if(!string.IsNullOrEmpty(publicFlag)&&!bool.TryParse(publicFlag,out _))return false;
        var publicEnabled=bool.TryParse(publicFlag,out var isPublic)&&isPublic;
        if(!string.IsNullOrEmpty(testPhone)&&testRecipient is null)return false;
        return publicEnabled ? testRecipient is null : testRecipient is not null;
    }

    public bool Enabled=>Settings(out _,out _,out _);

    public async Task<bool> SendAsync(string phone,string code,CancellationToken ct)
    {
        if(!Settings(out var apiKey,out var template,out var testRecipient)
            ||CustomerPhone.Normalize(phone)!=phone||!CustomerPhone.ValidCode(code)
            ||(testRecipient is not null&&testRecipient!=phone)||ct.IsCancellationRequested)
            return false;
        try
        {
            using var request=new HttpRequestMessage(HttpMethod.Post,
                new Uri("https://api.kavenegar.com/v1/"+Uri.EscapeDataString(apiKey)+"/verify/lookup.json"));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Content=new FormUrlEncodedContent(new Dictionary<string,string>
            {
                ["receptor"]="0"+phone[3..],
                ["token"]=code,
                ["template"]=template,
                ["type"]="sms"
            });
            using var response=await client.SendAsync(request,HttpCompletionOption.ResponseContentRead,ct);
            if(response.StatusCode!=HttpStatusCode.OK)return false;
            using var payload=JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            var root=payload.RootElement;
            if(root.ValueKind!=JsonValueKind.Object
                ||!root.TryGetProperty("return",out var status)||!Number(status,"status",out var returnCode)||returnCode!=200
                ||!root.TryGetProperty("entries",out var entries)||entries.ValueKind!=JsonValueKind.Array||entries.GetArrayLength()!=1)
                return false;
            var entry=entries[0];
            // Accepted/queued, carrier accepted, or delivered only. Never claim a
            // rejected, scheduled, canceled or ambiguous response is a successful send.
            if(!Number(entry,"messageid",out var messageId)||messageId<=0
                ||!Number(entry,"status",out var messageStatus)||messageStatus is not (1 or 4 or 5 or 10))
                return false;
            // Some provider examples mask the receptor. Where a real number is returned,
            // it must agree with the requested recipient.
            if(entry.TryGetProperty("receptor",out var receptor)&&receptor.ValueKind==JsonValueKind.String
                &&CustomerPhone.Normalize(receptor.GetString()) is string returnedPhone&&returnedPhone!=phone)
                return false;
            return !ct.IsCancellationRequested;
        }
        // Do not surface exceptions: provider URLs contain the key and response bodies may
        // contain the OTP/phone. A timeout is ambiguous and must never trigger automatic resend.
        catch(HttpRequestException){return false;}
        catch(OperationCanceledException){return false;}
        catch(JsonException){return false;}
        catch(IOException){return false;}
    }

    private static bool Number(JsonElement node,string property,out long number)
    {
        number=0;
        return node.ValueKind==JsonValueKind.Object&&node.TryGetProperty(property,out var value)
            &&value.ValueKind==JsonValueKind.Number&&value.TryGetInt64(out number);
    }

    public void Dispose()=>client.Dispose();
}
