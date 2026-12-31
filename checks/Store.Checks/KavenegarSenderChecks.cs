using System.Net;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Store.Services;

internal static class KavenegarSenderChecks
{
    // All credentials, numbers and responses are synthetic; the only transport used
    // by this check is an in-memory HttpMessageHandler. Never contact an SMS service.
    private const string Phone="+989120000000";
    private const string Code="000123";
    private const string Key="synthetic-key-for-offline-tests";
    private const string Prefix="CustomerAuth:Kavenegar:";
    private static void Check(bool condition,string label)
    {
        if(!condition)throw new InvalidOperationException(label);
        Console.WriteLine("PASS: "+label);
    }

    private static IConfiguration Config(params (string Key,string? Value)[] changes)
    {
        var settings=new Dictionary<string,string?>
        {
            ["CustomerAuth:Provider"]="Kavenegar",
            [Prefix+"ApiKey"]=Key,
            [Prefix+"Template"]="offline-test",
            [Prefix+"TemplateApproved"]="true",
            [Prefix+"PublicEnabled"]="false",
            [Prefix+"TestRecipient"]=Phone
        };
        foreach(var change in changes)settings[change.Key]=change.Value;
        return new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
    }
    private static HttpResponseMessage Reply(string body,HttpStatusCode status=HttpStatusCode.OK)=>
        new(status){Content=new StringContent(body,Encoding.UTF8,"application/json")};
    private static string Success(int status=5,long id=1234,string phone="09120000000")=>
        $$"""{"return":{"status":200},"entries":[{"messageid":{{id}},"status":{{status}},"receptor":"{{phone}}"}]}""";
    private sealed class FakeHandler(Func<HttpRequestMessage,CancellationToken,Task<HttpResponseMessage>> send):HttpMessageHandler
    {
        public int Calls {get;private set;}
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken)
        {
            Calls++;
            return send(request,cancellationToken);
        }
    }
    private sealed class FakeHost:IWebHostEnvironment
    {
        public string EnvironmentName {get;set;}=Environments.Production;
        public string ApplicationName {get;set;}="OfflineTests";
        public string WebRootPath {get;set;}="";
        public IFileProvider WebRootFileProvider {get;set;}=new NullFileProvider();
        public string ContentRootPath {get;set;}="";
        public IFileProvider ContentRootFileProvider {get;set;}=new NullFileProvider();
    }
    private static KavenegarCustomerOtpSender Sender(IConfiguration config,FakeHandler handler,
        string environment = "Production",TimeSpan? timeout=null)=>
        new(config,new FakeHost{EnvironmentName=environment},new HttpClient(handler)
        {
            Timeout=timeout??TimeSpan.FromSeconds(8),
            MaxResponseContentBufferSize=32*1024
        });

    public static async Task RunAsync()
    {
        var capture=new FakeHandler(async (request,ct)=>
        {
            Check(request.Method==HttpMethod.Post,"Kavenegar OTP uses POST");
            Check(request.RequestUri!.Scheme=="https"&&request.RequestUri.Host=="api.kavenegar.com"
                &&request.RequestUri.AbsolutePath=="/v1/"+Key+"/verify/lookup.json"
                &&string.IsNullOrEmpty(request.RequestUri.Query),"Kavenegar official fixed HTTPS endpoint; no OTP/phone in query");
            Check(request.Content?.Headers.ContentType?.MediaType=="application/x-www-form-urlencoded","OTP form content type");
            Check(await request.Content!.ReadAsStringAsync(ct)=="receptor=09120000000&token=000123&template=offline-test&type=sms","Iranian receptor, leading-zero OTP, template and SMS fields");
            return Reply(Success());
        });
        using(var sender=Sender(Config(),capture))
        {
            Check(sender.Enabled,"explicit approved test-only sender is enabled");
            Check(await sender.SendAsync(Phone,Code,default)&&capture.Calls==1,"provider genuine accepted SMS acknowledgment succeeds once");
            Check(!await sender.SendAsync("+989120000001",Code,default)&&capture.Calls==1,"test-only recipient gate never sends to another number");
            Check(!await sender.SendAsync("09120000000",Code,default)&&capture.Calls==1,"noncanonical phone rejected before provider call");
            Check(!await sender.SendAsync(Phone,"12345",default)&&capture.Calls==1,"invalid OTP rejected before provider call");
            using var canceled=new CancellationTokenSource();
            canceled.Cancel();
            Check(!await sender.SendAsync(Phone,Code,canceled.Token)&&capture.Calls==1,"canceled request never sends");
        }

        var disabledCases=new (IConfiguration Config,string Environment,string Label)[]
        {
            (Config(("CustomerAuth:Provider","Disabled")),Environments.Production,"default disabled provider"),
            (Config(("CustomerAuth:Provider","Development")),Environments.Production,"production cannot use development sender"),
            (Config(("CustomerAuth:Provider","Unknown")),Environments.Production,"unknown provider"),
            (Config(),Environments.Development,"development never sends real OTP"),
            (Config(),Environments.Staging,"staging never sends real OTP"),
            (Config((Prefix+"ApiKey",null)),Environments.Production,"missing API key"),
            (Config((Prefix+"ApiKey","bad/path?x=1")),Environments.Production,"invalid API key characters"),
            (Config((Prefix+"Template",null)),Environments.Production,"missing template"),
            (Config((Prefix+"Template","bad_name")),Environments.Production,"invalid template name"),
            (Config((Prefix+"TemplateApproved","false")),Environments.Production,"unapproved template"),
            (Config((Prefix+"TemplateApproved","nonsense")),Environments.Production,"malformed approval configuration"),
            (Config((Prefix+"TestRecipient","")),Environments.Production,"empty test recipient and public disabled"),
            (Config((Prefix+"TestRecipient","abc")),Environments.Production,"invalid test recipient"),
            (Config((Prefix+"PublicEnabled","true")),Environments.Production,"conflicting public and test-only modes"),
            (Config((Prefix+"PublicEnabled","invalid")),Environments.Production,"malformed public mode")
        };
        foreach(var item in disabledCases)
        {
            var handler=new FakeHandler((_,_)=>Task.FromResult(Reply(Success())));
            using var sender=Sender(item.Config,handler,item.Environment);
            Check(!sender.Enabled&&!await sender.SendAsync(Phone,Code,default)&&handler.Calls==0,"Kavenegar fails closed: "+item.Label);
        }

        var publicHandler=new FakeHandler((_,_)=>Task.FromResult(Reply(Success())));
        using(var sender=Sender(Config((Prefix+"PublicEnabled","true"),(Prefix+"TestRecipient",null)),publicHandler))
            Check(sender.Enabled&&await sender.SendAsync(Phone,Code,default)&&publicHandler.Calls==1,"explicit public switch, no test recipient");

        foreach(var status in new[]{1,4,5,10})
        {
            var handler=new FakeHandler((_,_)=>Task.FromResult(Reply(Success(status))));
            using var sender=Sender(Config(),handler);
            Check(await sender.SendAsync(Phone,Code,default)&&handler.Calls==1,"SMS acceptance status "+status+" accepted once");
        }
        foreach(var status in new[]{2,6,11,13,14,100,999})
        {
            var handler=new FakeHandler((_,_)=>Task.FromResult(Reply(Success(status))));
            using var sender=Sender(Config(),handler);
            Check(!await sender.SendAsync(Phone,Code,default)&&handler.Calls==1,"non-success SMS status "+status+" never acknowledges or retries");
        }
        var invalidBodies=new[]
        {
            """{"return":{"status":424},"entries":[{"messageid":1,"status":5}]}""",
            """{"return":{"status":418},"entries":[]}""",
            """{"return":{"status":426},"entries":[]}""",
            """{"return":{"status":200},"entries":[]}""",
            """{"return":{"status":200},"entries":[{"messageid":1,"status":5},{"messageid":2,"status":5}]}""",
            """{"return":{"status":200},"entries":[{"messageid":1}]}""",
            """{"return":{"status":"200"},"entries":[{"messageid":1,"status":5}]}""",
            Success(id:0),
            Success(phone:"09120000001"),
            "not JSON",
            "null",
            new string('x',40*1024)
        };
        foreach(var body in invalidBodies)
        {
            var handler=new FakeHandler((_,_)=>Task.FromResult(Reply(body)));
            using var sender=Sender(Config(),handler);
            Check(!await sender.SendAsync(Phone,Code,default)&&handler.Calls==1,"provider malformed/rejected response fails closed without retry");
        }
        foreach(var status in new[]{HttpStatusCode.BadRequest,HttpStatusCode.Forbidden,HttpStatusCode.TooManyRequests,HttpStatusCode.BadGateway,HttpStatusCode.Found})
        {
            var handler=new FakeHandler((_,_)=>Task.FromResult(Reply(Success(),status)));
            using var sender=Sender(Config(),handler);
            Check(!await sender.SendAsync(Phone,Code,default)&&handler.Calls==1,"non-200 HTTP response cannot acknowledge OTP");
        }
        var networkError=new FakeHandler((_,_)=>Task.FromException<HttpResponseMessage>(new HttpRequestException("synthetic transport error")));
        using(var sender=Sender(Config(),networkError))
            Check(!await sender.SendAsync(Phone,Code,default)&&networkError.Calls==1,"network failure returns safe false without retry");
        var timeout=new FakeHandler(async (_,ct)=>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan,ct);
            return Reply(Success());
        });
        using(var sender=Sender(Config(),timeout,timeout:TimeSpan.FromMilliseconds(50)))
            Check(!await sender.SendAsync(Phone,Code,default)&&timeout.Calls==1,"HTTP timeout returns false without retry");
    }
}
