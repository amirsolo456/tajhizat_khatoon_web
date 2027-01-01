using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Store.Services.Payments;

// Explicit provider contract; no transport retry and no status-only settlement.
internal sealed class ZibalGateway : IDisposable
{
    internal const string Origin="https://gateway.zibal.ir";
    internal const string Callback="https://ariadamkhatoon.com/payments/zibal/callback";
    private readonly string merchant;
    private readonly HttpClient http;
    private readonly ILogger<ZibalGateway>? diagnostics;
    internal ZibalGateway(string merchantId,HttpMessageHandler? fixture=null,ILogger<ZibalGateway>? diagnostics=null)
    {
        if(!ValidMerchant(merchantId))throw new InvalidOperationException("Invalid protected Zibal merchant.");
        merchant=merchantId;
        this.diagnostics=diagnostics;
        http=new HttpClient(fixture??new HttpClientHandler{AllowAutoRedirect=false},true){Timeout=TimeSpan.FromSeconds(15)};
    }
    internal static bool ValidMerchant(string? value)=>value is {Length:>=16 and <=128}&&value.All(c=>char.IsAsciiLetterOrDigit(c)||c=='-'||c=='_')&&
        !value.Equals("zibal",StringComparison.OrdinalIgnoreCase);
    internal static bool ValidTrack(string? value)=>value is {Length:>=1 and <=19}&&value[0]!='0'&&value.All(char.IsAsciiDigit)&&
        long.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out var id)&&id>0;
    internal static bool ValidAmount(long amount)=>amount>=1000&&ZarinpalGateway.ValidAmount(amount);
    internal static Uri Redirect(string track)=>ValidTrack(track)?new(Origin+"/start/"+track):throw new ArgumentException("Invalid track.");
    private static long? Number(JsonElement obj,string name)
        =>obj.TryGetProperty(name,out var v)&&v.ValueKind==JsonValueKind.Number&&v.TryGetInt64(out var n)?n:null;
    private static long? Reference(JsonElement obj)
    {
        if(Number(obj,"refNumber") is long n)return n;
        if(obj.TryGetProperty("refNumber",out var v)&&v.ValueKind==JsonValueKind.String&&ValidTrack(v.GetString()))return long.Parse(v.GetString()!,CultureInfo.InvariantCulture);
        return null;
    }
    // Never pass a response, URL, credential, exception, track, reference or order
    // number to logging. Only a fixed operation/category and bounded numeric
    // status/result are permitted; an unknown outcome is still quarantined.
    private void Failure(string operation,string category,int? httpStatus=null,long? providerResult=null)
        =>diagnostics?.LogWarning(new EventId(1810,"ZibalDiagnostic"),
            "Zibal {Operation}: {FailureCategory}; HTTP={HttpStatus}; Result={ProviderResult}.",
            operation,category,httpStatus,providerResult is >= -999 and <= 999?providerResult:null);
    private async Task<JsonElement?> SendAsync(string operation,object data,CancellationToken caller)
    {
        using var deadline=CancellationTokenSource.CreateLinkedTokenSource(caller);deadline.CancelAfter(TimeSpan.FromSeconds(15));var ct=deadline.Token;
        int? status=null;
        try
        {
            using var request=new HttpRequestMessage(HttpMethod.Post,Origin+"/v1/"+operation){Content=JsonContent.Create(data)};
            using var response=await http.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct);
            status=(int)response.StatusCode;
            // Do not follow redirect or regard any non-200 response as evidence.
            await using var stream=await response.Content.ReadAsStreamAsync(ct);
            using var buffer=new MemoryStream();var chunk=new byte[4096];int read;
            while((read=await stream.ReadAsync(chunk,ct))>0)
            {
                if(buffer.Length+read>32768){Failure(operation,"ResponseTooLarge",status);return null;}
                buffer.Write(chunk,0,read);
            }
            using var json=JsonDocument.Parse(buffer.ToArray(),new JsonDocumentOptions{MaxDepth=8});
            var root=json.RootElement;
            if(root.ValueKind!=JsonValueKind.Object||root.EnumerateObject().GroupBy(x=>x.Name,StringComparer.OrdinalIgnoreCase).Any(g=>g.Count()!=1))
            {
                Failure(operation,"InvalidResponseShape",status);return null;
            }
            if(response.StatusCode!=HttpStatusCode.OK)
            {
                Failure(operation,"HttpStatus",status,Number(root,"result"));return null;
            }
            return root.Clone();
        }
        catch(HttpRequestException){Failure(operation,"Transport",status);return null;}
        catch(IOException){Failure(operation,"ResponseRead",status);return null;}
        catch(JsonException){Failure(operation,"InvalidJson",status);return null;}
        catch(OperationCanceledException){Failure(operation,caller.IsCancellationRequested?"CallerCancelled":"Timeout",status);return null;}
    }
    internal async Task<ZarinpalRequestResult> RequestAsync(long amount,string number,CancellationToken ct)
    {
        if(!ValidAmount(amount)||number.Length!=35||!number.StartsWith("KH-",StringComparison.Ordinal)||!number.Skip(3).All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F'))
            return new(ZarinpalRequestState.InvalidInput);
        var r=await SendAsync("request",new{merchant,amount,callbackUrl=Callback,orderId=number},ct);
        if(r is not JsonElement reply)return new(ZarinpalRequestState.Indeterminate);
        var code=Number(reply,"result");
        if(code!=100){Failure("request","ProviderResult",200,code);return new(ZarinpalRequestState.Indeterminate);}
        if(Number(reply,"trackId") is not long id||id<=0)
        {
            Failure("request","InvalidTrack",200,code);return new(ZarinpalRequestState.Indeterminate);
        }
        var track=id.ToString(CultureInfo.InvariantCulture);
        return new(ZarinpalRequestState.ReadyToRedirect,100,track,Redirect(track));
    }
    internal async Task<ZarinpalVerifyResult> VerifyAsync(long amount,string? track,CancellationToken ct)
    {
        if(!ValidAmount(amount)||!ValidTrack(track))return new(ZarinpalVerifyState.InvalidInput);
        var r=await SendAsync("verify",new{merchant,trackId=long.Parse(track!,CultureInfo.InvariantCulture)},ct);
        if(r is not JsonElement reply)return new(ZarinpalVerifyState.Indeterminate);
        var code=Number(reply,"result");
        if(reply.TryGetProperty("trackId",out _)&&Number(reply,"trackId")!=long.Parse(track!,CultureInfo.InvariantCulture))
        {
            Failure("verify","TrackMismatch",200,code);return new(ZarinpalVerifyState.Indeterminate);
        }
        if(code==201)return new(ZarinpalVerifyState.AlreadyVerified,201);
        if(code!=100||Number(reply,"status")!=1||Number(reply,"amount")!=amount||Reference(reply) is not long reference||reference<=0)
        {
            Failure("verify",code!=100?"ProviderResult":"InvalidEvidence",200,code);
            return new(ZarinpalVerifyState.Indeterminate,code==100?100:null);
        }
        return new(ZarinpalVerifyState.Verified,100,reference,amount);
    }
    internal static (string Authority,bool Verify)? ParseCallback(IQueryCollection q)
    {
        if(q.Count is <2 or >5||q.Keys.Any(k=>k is not ("trackId" or "success" or "status" or "orderId" or "refNumber"))||
            q.Any(pair=>pair.Value.Count!=1)||!q.TryGetValue("trackId",out var track)||!ValidTrack(track[0])||
            !q.TryGetValue("success",out var success)||success[0] is not ("0" or "1"))return null;
        int? code=null;
        if(q.TryGetValue("status",out var status))
        {
            if(!int.TryParse(status[0],NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out var parsed))return null;
            code=parsed;
        }
        // Some official integrations return only success/trackId; optional
        // orderId/refNumber are ignored. A success hint only triggers server verification.
        return(track[0]!,success[0]=="1"&&code is null or 1 or 2);
    }
    public void Dispose()=>http.Dispose();
}
