using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Store.Services.Payments;

static void Check(bool condition, string name)
{
    if (!condition) throw new InvalidOperationException(name);
    Console.WriteLine("PASS: " + name);
}
static void Reject(Action operation, string name)
{
    try { operation(); }
    catch (InvalidOperationException) { Console.WriteLine("PASS: " + name); return; }
    throw new Exception(name);
}

const string merchant = "12345678-1234-4321-8765-123456789abc"; // synthetic, never transmitted to network
const string number = "KH-0123456789ABCDEF0123456789ABCDEF";
const long amount = 35_000_001L; // exact IRR, not round-tripped through Toman
var authority = "A" + new string('0', 34) + "b";
var sandboxAuthority = "S" + new string('0', 34) + "b";

static ZarinpalGatewaySettings Config(string? mode, string? merchantId, string? origin, string environment)
{
    var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Payments:Zarinpal:Mode"] = mode,
        ["Payments:Zarinpal:MerchantId"] = merchantId,
        ["Payments:Zarinpal:CallbackOrigin"] = origin,
    }).Build();
    return ZarinpalGatewaySettings.Read(configuration, new TestEnvironment { EnvironmentName = environment });
}

var disabled = Config(null, null, null, Environments.Production);
Check(disabled.Mode == ZarinpalMode.Disabled && disabled.CallbackUri is null, "absent configuration is disabled");
Check(Config("Disabled", "not a merchant", "http://example.invalid", Environments.Production).Mode ==
    ZarinpalMode.Disabled, "explicit disable ignores inactive credentials");
Reject(() => Config("Unexpected", merchant, "https://ariadamkhatoon.com", Environments.Production),
    "unknown mode rejected");
Reject(() => Config("Sandbox", merchant, "https://localhost:5001", Environments.Production),
    "sandbox cannot run in Production");
Reject(() => Config("Live", merchant, "https://ariadamkhatoon.com", Environments.Development),
    "live cannot run in Development");
Reject(() => Config("Live", merchant, "https://ariadamkhatoon.com", Environments.Staging),
    "live cannot run in an unapproved environment");
foreach (var value in new[] { "", "wrong", "00000000-0000-0000-0000-000000000000", merchant.Replace("-", "") })
    Reject(() => Config("Live", value, "https://ariadamkhatoon.com", Environments.Production),
        "invalid merchant format rejected");
foreach (var value in new[] { "http://ariadamkhatoon.com", "https://example.invalid", "https://www.ariadamkhatoon.com",
    "https://ariadamkhatoon.com.evil.invalid", "https://ariadamkhatoon.com@evil.invalid",
    "https://evil@ariadamkhatoon.com", "https://ariadamkhatoon.com:8443", "https://ariadamkhatoon.com/path",
    "https://ariadamkhatoon.com/?next=evil", "https://ariadamkhatoon.com/#callback",
    "https://ariadamkhatoon.com\\evil", " https://ariadamkhatoon.com", "https://ariadamkhatoon.com/%2F" })
    Reject(() => Config("Live", merchant, value, Environments.Production),
        "untrusted callback origin rejected");
Reject(() => Config("Sandbox", merchant, "https://ariadamkhatoon.com", Environments.Development),
    "sandbox never uses the public callback origin");

var live = Config("Live", merchant, "https://ariadamkhatoon.com", Environments.Production);
var sandbox = Config("Sandbox", merchant, "https://localhost:5001", Environments.Development);
Check(live.CallbackUri!.AbsoluteUri == "https://ariadamkhatoon.com/payments/zarinpal/callback" &&
    sandbox.CallbackUri!.AbsoluteUri == "https://localhost:5001/payments/zarinpal/callback",
    "callback constructed from approved HTTPS origin, not request Host");
Check(!live.ToString()!.Contains(merchant, StringComparison.Ordinal), "configuration does not stringify merchant");

static HttpResponseMessage Reply(string json, HttpStatusCode status = HttpStatusCode.OK) => new(status)
{
    Content = new StringContent(json, Encoding.UTF8, "application/json")
};
static string Requested(string authority) => JsonSerializer.Serialize(new
{
    data = new { code = 100, authority, redirect = "https://untrusted.invalid/evil", card_pan = "test" },
    errors = Array.Empty<object>()
});
static ZarinpalGateway Use(ZarinpalGatewaySettings settings, MockHandler handler, TimeSpan? timeout = null)
    => new(settings, handler, timeout ?? TimeSpan.FromSeconds(5));

var neverCalled = new MockHandler((_, _) => throw new Exception("Network must not be used"));
using (var gateway = Use(disabled, neverCalled))
{
    Check((await gateway.RequestAsync(amount, number)).State == ZarinpalRequestState.Disabled &&
        (await gateway.VerifyAsync(amount, authority)).State == ZarinpalVerifyState.Disabled &&
        gateway.ClassifyCallback("OK", authority, authority) == ZarinpalCallbackHint.Invalid &&
        neverCalled.Calls == 0, "disabled provider performs no external operations");
}

var requestHandler = new MockHandler(async (message, ct) =>
{
    Check(message.Method == HttpMethod.Post &&
        message.RequestUri!.AbsoluteUri == "https://payment.zarinpal.com/pg/v4/payment/request.json",
        "request uses documented fixed HTTPS v4 endpoint");
    Check(message.Content!.Headers.ContentType!.MediaType == "application/json" &&
        message.Headers.Accept.Any(x => x.MediaType == "application/json"),
        "request explicitly sends JSON");
    using var body = JsonDocument.Parse(await message.Content.ReadAsStringAsync(ct));
    var fields = body.RootElement;
    Check(fields.GetProperty("merchant_id").GetString() == merchant &&
        fields.GetProperty("amount").GetInt64() == amount &&
        fields.GetProperty("currency").GetString() == "IRR" &&
        fields.GetProperty("callback_url").GetString() == live.CallbackUri!.AbsoluteUri,
        "request sends exact integer IRR (no conversion) and canonical callback");
    var metadata = fields.GetProperty("metadata");
    Check(metadata.GetProperty("order_id").GetString() == number &&
        metadata.GetProperty("auto_verify").ValueKind == JsonValueKind.False &&
        !metadata.TryGetProperty("mobile", out _) && !metadata.TryGetProperty("email", out _) &&
        !fields.TryGetProperty("card_pan", out _), "manual verification requested with no personal/card metadata");
    return Reply(Requested(authority));
});
using (var gateway = Use(live, requestHandler))
{
    foreach (var invalidAmount in new[] { 0L, -1L, ZarinpalGateway.MaximumAmountIrr + 1, long.MaxValue })
    {
        Check((await gateway.RequestAsync(invalidAmount, number)).State == ZarinpalRequestState.InvalidInput,
            "invalid or too-large IRR request rejected");
        Check((await gateway.VerifyAsync(invalidAmount, authority)).State == ZarinpalVerifyState.InvalidInput,
            "invalid or too-large verify amount rejected");
    }
    foreach (var invalidNumber in new[] { "", "KH-../../", number.ToLowerInvariant(), new string('A', 500) })
        Check((await gateway.RequestAsync(amount, invalidNumber)).State == ZarinpalRequestState.InvalidInput,
            "invalid order number rejected");
    foreach (var invalidAuthority in new[] { "A", sandboxAuthority, authority[..^1] + "/", authority[..^1] + "é",
        authority[..^1] + "?", authority.ToLowerInvariant(), authority + "#fragment" })
    {
        Check((await gateway.VerifyAsync(amount, invalidAuthority)).State == ZarinpalVerifyState.InvalidInput,
            "invalid or cross-mode authority blocked");
        Check(gateway.ClassifyCallback("OK", invalidAuthority, authority) == ZarinpalCallbackHint.Invalid,
            "callback authority must match persisted authority");
    }
    Check(requestHandler.Calls == 0, "invalid requests never reach handler");

    var requested = await gateway.RequestAsync(amount, number);
    Check(requested.State == ZarinpalRequestState.ReadyToRedirect &&
        requested.Authority == authority &&
        requested.Redirect!.AbsoluteUri == "https://payment.zarinpal.com/pg/StartPay/" + authority,
        "only validated authority builds StartPay, provider redirect ignored");
    Check(requestHandler.Calls == 1, "request sent exactly once");
    Check(gateway.ClassifyCallback("OK", authority, authority) == ZarinpalCallbackHint.VerifyRequired &&
        gateway.ClassifyCallback("NOK", authority, authority) == ZarinpalCallbackHint.NotSuccessful &&
        gateway.ClassifyCallback("ok", authority, authority) == ZarinpalCallbackHint.Invalid &&
        gateway.ClassifyCallback("OK", authority, null) == ZarinpalCallbackHint.Invalid,
        "matching callback is a hint, not payment proof");
    Check(requestHandler.Calls == 1, "callback hint does not send verification or request");
}

var sandboxHandler = new MockHandler(async (message, ct) =>
{
    Check(message.RequestUri!.AbsoluteUri == "https://sandbox.zarinpal.com/pg/v4/payment/request.json",
        "sandbox uses its own fixed endpoint");
    using var body = JsonDocument.Parse(await message.Content!.ReadAsStringAsync(ct));
    Check(body.RootElement.GetProperty("currency").GetString() == "IRR", "sandbox uses the same server IRR amount contract");
    return Reply(Requested(sandboxAuthority));
});
using (var gateway = Use(sandbox, sandboxHandler))
{
    var requested = await gateway.RequestAsync(amount, number);
    Check(requested.State == ZarinpalRequestState.ReadyToRedirect &&
        requested.Redirect!.AbsoluteUri == "https://sandbox.zarinpal.com/pg/StartPay/" + sandboxAuthority,
        "sandbox authority starts S and redirects only to sandbox");
    Check((await gateway.VerifyAsync(amount, authority)).State == ZarinpalVerifyState.InvalidInput &&
        sandboxHandler.Calls == 1, "sandbox never verifies a live authority");
}

foreach (var badAuthority in new[] { sandboxAuthority, authority[..^1] + "/", authority[..^1] + "é",
    "https://evil.invalid", "A", authority + "b" })
{
    var handler = new MockHandler((_, _) => Task.FromResult(Reply(Requested(badAuthority))));
    using var gateway = Use(live, handler);
    var result = await gateway.RequestAsync(amount, number);
    Check(result.State == ZarinpalRequestState.Indeterminate && result.Redirect is null,
        "malformed provider authority never yields redirect");
}

const long reference = 123456789012345L;
var verifyHandler = new MockHandler(async (message, ct) =>
{
    Check(message.Method == HttpMethod.Post &&
        message.RequestUri!.AbsoluteUri == "https://payment.zarinpal.com/pg/v4/payment/verify.json",
        "server-side verification fixed HTTPS v4 endpoint");
    using var body = JsonDocument.Parse(await message.Content!.ReadAsStringAsync(ct));
    var fields = body.RootElement;
    Check(fields.GetProperty("merchant_id").GetString() == merchant &&
        fields.GetProperty("authority").GetString() == authority &&
        fields.GetProperty("amount").GetInt64() == amount &&
        !fields.TryGetProperty("Status", out _) && !fields.TryGetProperty("currency", out _),
        "verification uses saved exact IRR, authority and merchant; no client status/currency");
    return Reply(JsonSerializer.Serialize(new
    {
        data = new { code = 100, ref_id = reference, card_hash = "never retained", card_pan = "never retained" },
        errors = Array.Empty<object>()
    }));
});
using (var gateway = Use(live, verifyHandler))
{
    var verified = await gateway.VerifyAsync(amount, authority);
    Check(verified.State == ZarinpalVerifyState.Verified && verified.ProviderCode == 100 &&
        verified.Reference == reference && verified.VerifiedAmountIrr == amount,
        "100 plus positive numeric reference returns verified server-side amount");
    Check(verifyHandler.Calls == 1, "verification sent exactly once");
}

foreach (var json in new[]
{
    """{"data":{"code":101,"ref_id":201},"errors":[]}""",
    """{"data":{"code":101},"errors":[]}"""
})
{
    using var gateway = Use(live, new MockHandler((_, _) => Task.FromResult(Reply(json))));
    var result = await gateway.VerifyAsync(amount, authority);
    Check(result.State == ZarinpalVerifyState.AlreadyVerified && result.ProviderCode == 101 &&
        result.VerifiedAmountIrr == null, "101 is a distinct reconciliation result, not a new verification");
}
foreach (var error in new[] { -50, -51, -53, -54 })
{
    var json = JsonSerializer.Serialize(new { data = Array.Empty<object>(), errors = new { code = error, message = "private" } });
    using var gateway = Use(live, new MockHandler((_, _) => Task.FromResult(Reply(json, HttpStatusCode.BadRequest))));
    var result = await gateway.VerifyAsync(amount, authority);
    Check(result.State == ZarinpalVerifyState.Rejected && result.ProviderCode == error &&
        result.VerifiedAmountIrr is null && result.Reference is null,
        "documented provider rejection (including amount mismatch) never becomes verified");
}
using (var gateway = Use(live, new MockHandler((_, _) => Task.FromResult(
    Reply("""{"data":[],"errors":{"code":-11,"message":"inactive"}}""", HttpStatusCode.BadRequest)))))
{
    var result = await gateway.RequestAsync(amount, number);
    Check(result.State == ZarinpalRequestState.Rejected && result.ProviderCode == -11 &&
        result.Redirect is null, "inactive merchant never redirects");
}

foreach (var defective in new[]
{
    "{}",
    "invalid-json",
    """{"data":{"code":100},"errors":[]}""",
    """{"data":{"code":100,"ref_id":0},"errors":[]}""",
    """{"data":{"code":100,"ref_id":"201"},"errors":[]}""",
    """{"data":{"code":100,"ref_id":201},"errors":{"code":-53}}""",
    """{"data":{"code":100,"ref_id":201,"ref_id":202},"errors":[]}""",
    """{"data":{"code":100,"ref_id":201,"amount":1},"errors":[]}""",
    """{"data":{"code":100,"ref_id":201,"currency":"IRT"},"errors":[]}""",
    """{"data":{"code":100,"ref_id":201,"authority":"Awrong"},"errors":[]}""",
    """{"data":{"code":101,"ref_id":201},"errors":[{"code":-50}]}""",
    """{"data":{"code":999,"ref_id":201},"errors":[]}""",
    """{"data":{"code":"100","ref_id":201},"errors":[]}""",
    new string('x', 32 * 1024 + 1)
})
{
    var handler = new MockHandler((_, _) => Task.FromResult(Reply(defective)));
    using var gateway = Use(live, handler);
    var result = await gateway.VerifyAsync(amount, authority);
    Check(result.State == ZarinpalVerifyState.Indeterminate && result.VerifiedAmountIrr is null &&
        handler.Calls == 1, "untrustworthy response is indeterminate, with no retry or false success");
}
foreach (var status in new[] { HttpStatusCode.Redirect, HttpStatusCode.InternalServerError })
{
    var handler = new MockHandler((_, _) => Task.FromResult(Reply(Requested(authority), status)));
    using var gateway = Use(live, handler);
    Check((await gateway.RequestAsync(amount, number)).State == ZarinpalRequestState.Indeterminate &&
        handler.Calls == 1, "redirect or server failure never yields payment redirect");
}

var networkFailure = new MockHandler((_, _) => throw new HttpRequestException("synthetic transport failure"));
using (var gateway = Use(live, networkFailure))
{
    Check((await gateway.RequestAsync(amount, number)).State == ZarinpalRequestState.Indeterminate &&
        networkFailure.Calls == 1, "network exception is indeterminate, never blindly retried");
}
var timeoutHandler = new MockHandler(async (_, ct) =>
{
    await Task.Delay(Timeout.InfiniteTimeSpan, ct);
    throw new Exception("Timeout test did not cancel.");
});
using (var gateway = Use(live, timeoutHandler, TimeSpan.FromMilliseconds(20)))
{
    Check((await gateway.VerifyAsync(amount, authority)).State == ZarinpalVerifyState.Indeterminate &&
        timeoutHandler.Calls == 1, "bounded deadline and no retry on timeout");
}
using (var canceled = new CancellationTokenSource())
using (var gateway = Use(live, timeoutHandler))
{
    canceled.Cancel();
    bool propagated = false;
    try { await gateway.VerifyAsync(amount, authority, canceled.Token); }
    catch (OperationCanceledException) { propagated = true; }
    Check(propagated, "caller cancellation is not misclassified as rejection or payment");
}

var inquiryHandler=new MockHandler(async (message,ct)=>
{
    Check(message.Method==HttpMethod.Post&&message.RequestUri!.AbsoluteUri=="https://payment.zarinpal.com/pg/v4/payment/inquiry.json","inquiry uses only documented fixed HTTPS endpoint");
    using var body=JsonDocument.Parse(await message.Content!.ReadAsStringAsync(ct));
    Check(body.RootElement.EnumerateObject().Count()==2&&body.RootElement.GetProperty("merchant_id").GetString()==merchant&&
        body.RootElement.GetProperty("authority").GetString()==authority,"inquiry sends exact historical merchant and stored authority only");
    return Reply("""{"data":{"status":"REVERSED","code":100,"message":"Success"},"errors":[]}""");
});
using(var inquiry=Use(live,inquiryHandler))
    Check((await inquiry.InquiryAsync(authority)).Status==ZarinpalInquiryStatus.Reversed&&inquiryHandler.Calls==1,"documented REVERSED status parsed, no refund or verify request");
foreach(var status in new[]{"VERIFIED","PAID","IN_BANK","FAILED"})
{
    using var inquiry=Use(live,new MockHandler((_,_)=>Task.FromResult(Reply(JsonSerializer.Serialize(new{data=new{status,code=100},errors=Array.Empty<object>()})))));
    Check((await inquiry.InquiryAsync(authority)).Status is not null,"known inquiry status is status-only evidence");
}
foreach(var json in new[]{
    """{"data":{"status":"REVERSED","code":101},"errors":[]}""",
    """{"data":{"status":"REVERSED","code":100},"errors":{"code":-54}}""",
    """{"data":{"status":"reversed","code":100},"errors":[]}""",
    """{"data":{"status":"REVERSED","status":"PAID","code":100},"errors":[]}""",
    """{"data":{"status":"UNKNOWN","code":100},"errors":[]}""",
    """{"data":{"status":"REVERSED","code":100,"amount":1},"errors":[]}"""})
{
    using var inquiry=Use(live,new MockHandler((_,_)=>Task.FromResult(Reply(json))));
    Check((await inquiry.InquiryAsync(authority)).Status is null,"malformed or unsupported inquiry has no evidence");
}
using(var inquiry=Use(live,new MockHandler((_,_)=>Task.FromResult(Reply(JsonSerializer.Serialize(new{data=new{status="REVERSED",code=100,authority="A"+new string('z',35)},errors=Array.Empty<object>()}))))))
    Check((await inquiry.InquiryAsync(authority)).Status is null,"inquiry mismatched authority echo rejected");
var noInquiry=new MockHandler((_,_)=>throw new Exception("Inquiry must not call network"));
using(var inquiry=Use(disabled,noInquiry))Check((await inquiry.InquiryAsync(authority)).Status is null&&noInquiry.Calls==0,"disabled inquiry never calls transport");
using(var inquiry=Use(sandbox,noInquiry))Check((await inquiry.InquiryAsync(sandboxAuthority)).Status is null&&noInquiry.Calls==0,"sandbox inquiry not substituted");
var zbMerchant="synthetic_fixture_merchant_0001";var track="123456789012";
var zReq=new MockHandler(async (message,ct)=>
{
    Check(message.RequestUri!.AbsoluteUri=="https://gateway.zibal.ir/v1/request","Zibal fixed request URL");
    using var body=JsonDocument.Parse(await message.Content!.ReadAsStringAsync(ct));
    Check(body.RootElement.GetProperty("amount").GetInt64()==200000&&body.RootElement.GetProperty("callbackUrl").GetString()==ZibalGateway.Callback&&
        body.RootElement.GetProperty("merchant").GetString()==zbMerchant,"Zibal exact IRR and canonical callback");
    return Reply("""{"result":100,"trackId":123456789012}""");
});
using(var zb=new ZibalGateway(zbMerchant,zReq))
    Check((await zb.RequestAsync(200000,"KH-"+new string('A',32),CancellationToken.None)).Authority==track,"Zibal numeric track ID");
// A failed start must stay on the already owned receipt, never expose a
// provider message or silently redirect to the generic orders list.
foreach(var outcome in new[]{CoordinatorOutcome.Review,CoordinatorOutcome.Rejected,CoordinatorOutcome.Conflict,CoordinatorOutcome.Busy,CoordinatorOutcome.Forbidden})
{
    var response=LivePaymentEndpoints.StartResponse(number,new CoordinatorResult(outcome,Guid.NewGuid(),track,ZarinpalMode.ZibalLive));
    Check(response is RedirectHttpResult redirect&&redirect.Url=="/cart/order/"+number+"?paymentStartFailed=true"&&
        !redirect.Url.Contains(track,StringComparison.Ordinal),"failed start returns only validated order receipt and presentation flag");
}
Check(LivePaymentEndpoints.StartResponse(number,new CoordinatorResult(CoordinatorOutcome.NotFound)) is IStatusCodeHttpResult {StatusCode:404},
    "foreign/missing order stays not found");
Check(LivePaymentEndpoints.StartResponse("//evil.invalid",new CoordinatorResult(CoordinatorOutcome.Conflict)) is IStatusCodeHttpResult {StatusCode:400},
    "malformed order cannot alter redirect destination");
Check(LivePaymentEndpoints.StartResponse(number,new CoordinatorResult(CoordinatorOutcome.AuthorityReady,Authority:track,Mode:ZarinpalMode.ZibalLive))
    is RedirectHttpResult bankRedirect&&bankRedirect.Url=="https://gateway.zibal.ir/start/"+track,"successful Zibal redirect stays provider-pinned");
Check(LivePaymentEndpoints.StartResponse(number,new CoordinatorResult(CoordinatorOutcome.AuthorityReady,Authority:"https://evil.invalid/",Mode:ZarinpalMode.ZibalLive))
    is RedirectHttpResult invalidRedirect&&invalidRedirect.Url=="/cart/order/"+number+"?paymentStartFailed=true","invalid gateway authority not followed");

const string privatePayload="SYNTHETIC_NEVER_LOG_PAYLOAD";
foreach(var fixture in new[]{
    (Json:JsonSerializer.Serialize(new{result=103,trackId=123456789012L,merchant=zbMerchant,orderId=number,message=privatePayload}),Status:HttpStatusCode.OK,Category:"ProviderResult",Code:(long?)103),
    (Json:JsonSerializer.Serialize(new{result=103,message=privatePayload}),Status:HttpStatusCode.BadRequest,Category:"HttpStatus",Code:(long?)103),
    (Json:JsonSerializer.Serialize(new{result=100,message=privatePayload}),Status:HttpStatusCode.OK,Category:"InvalidTrack",Code:(long?)100),
    (Json:"""{"result":100,"result":103,"trackId":123456789012}""",Status:HttpStatusCode.OK,Category:"InvalidResponseShape",Code:(long?)null),
    (Json:privatePayload,Status:HttpStatusCode.BadGateway,Category:"InvalidJson",Code:(long?)null),
    (Json:JsonSerializer.Serialize(new{result=123456789012L,message=privatePayload}),Status:HttpStatusCode.OK,Category:"ProviderResult",Code:(long?)null)})
{
    var diagnostic=new DiagnosticLogger();
    var handler=new MockHandler((_,_)=>Task.FromResult(Reply(fixture.Json,fixture.Status)));
    using var zb=new ZibalGateway(zbMerchant,handler,diagnostic);
    var result=await zb.RequestAsync(10000,number,CancellationToken.None);
    Check(result.State==ZarinpalRequestState.Indeterminate&&result.Authority is null&&handler.Calls==1,"provider failure stays uncertain, no retry");
    var record=diagnostic.Entries.Single();
    Check(record.EventId.Id==1810&&record.Fields["Operation"] is "request"&&record.Fields["FailureCategory"] is string category&&
        category==fixture.Category&&Equals(record.Fields["HttpStatus"],(int)fixture.Status)&&Equals(record.Fields["ProviderResult"],fixture.Code)&&
        record.Exception is null&&record.Fields.Keys.Order().SequenceEqual(new[]{"FailureCategory","HttpStatus","Operation","ProviderResult","{OriginalFormat}"}.Order())&&
        !new[]{zbMerchant,number,track,privatePayload,"https://"}.Any(secret=>record.Message.Contains(secret,StringComparison.Ordinal)),
        "only fixed diagnostic category and bounded numeric result/status logged");
}
{
    var diagnostic=new DiagnosticLogger();
    var handler=new MockHandler((_,_)=>throw new HttpRequestException(privatePayload+" "+zbMerchant));
    using var zb=new ZibalGateway(zbMerchant,handler,diagnostic);
    Check((await zb.RequestAsync(10000,number,CancellationToken.None)).State==ZarinpalRequestState.Indeterminate&&handler.Calls==1,
        "transport exception remains unknown and never retried");
    var record=diagnostic.Entries.Single();
    Check(record.Fields["FailureCategory"] is "Transport"&&record.Exception is null&&!record.Message.Contains(privatePayload,StringComparison.Ordinal)&&
        !record.Message.Contains(zbMerchant,StringComparison.Ordinal),"exception text/credential not logged");
}
foreach(var fixture in new[]{
    (Json:"""{"result":100,"status":1,"amount":200000,"refNumber":9988}""",Outcome:ZarinpalVerifyState.Verified),
    (Json:"""{"result":201,"status":1,"amount":200000,"refNumber":9988}""",Outcome:ZarinpalVerifyState.AlreadyVerified),
    (Json:"""{"result":202,"status":3}""",Outcome:ZarinpalVerifyState.Indeterminate),
    (Json:"""{"result":100,"status":2,"amount":200000,"refNumber":9988}""",Outcome:ZarinpalVerifyState.Indeterminate),
    (Json:"""{"result":100,"status":1,"amount":200001,"refNumber":9988}""",Outcome:ZarinpalVerifyState.Indeterminate),
    (Json:"""{"result":100,"status":1,"amount":200000,"refNumber":9988,"trackId":7}""",Outcome:ZarinpalVerifyState.Indeterminate),
    (Json:"""{"result":100,"result":201,"status":1,"amount":200000,"refNumber":9988}""",Outcome:ZarinpalVerifyState.Indeterminate)})
{
    using var zb=new ZibalGateway(zbMerchant,new MockHandler(async (message,ct)=>
    {
        Check(message.RequestUri!.AbsoluteUri=="https://gateway.zibal.ir/v1/verify","Zibal fixed verify endpoint");
        using var body=JsonDocument.Parse(await message.Content!.ReadAsStringAsync(ct));
        Check(body.RootElement.GetProperty("trackId").GetInt64()==123456789012,"Zibal only persisted numeric trackId");
        return Reply(fixture.Json);
    }));
    Check((await zb.VerifyAsync(200000,track,CancellationToken.None)).State==fixture.Outcome,"Zibal verify evidence strict and no 201 success");
}
Check(!ZibalGateway.ValidTrack("000123")&&!ZibalGateway.ValidTrack("9223372036854775808")&&!ZibalGateway.ValidTrack("A123")&&
    ZibalGateway.Redirect(track).AbsoluteUri=="https://gateway.zibal.ir/start/"+track,"Zibal fixed redirect and strict decimal track");
var okCallback=new Microsoft.AspNetCore.Http.QueryCollection(new Dictionary<string,Microsoft.Extensions.Primitives.StringValues>
{{"trackId",track},{"success","1"},{"status","2"},{"refNumber","9988"}});
Check(ZibalGateway.ParseCallback(okCallback)?.Verify==true,"Zibal callback is only a verify hint");
var dupCallback=new Microsoft.AspNetCore.Http.QueryCollection(new Dictionary<string,Microsoft.Extensions.Primitives.StringValues>
{{"trackId",new Microsoft.Extensions.Primitives.StringValues(new[]{track,track})},{"success","1"}});
Check(ZibalGateway.ParseCallback(dupCallback) is null,"Zibal duplicate callback fields refused");
Console.WriteLine("All 011-A gateway checks passed (offline synthetic handlers only).");

sealed class MockHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
{
    public int Calls { get; private set; }
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Calls++;
        return send(request, cancellationToken);
    }
}
sealed class DiagnosticLogger:ILogger<ZibalGateway>
{
    public sealed record Entry(EventId EventId,string Message,Exception? Exception,IReadOnlyDictionary<string,object?> Fields);
    public List<Entry> Entries {get;}=[];
    public IDisposable? BeginScope<TState>(TState state) where TState:notnull=>null;
    public bool IsEnabled(LogLevel logLevel)=>true;
    public void Log<TState>(LogLevel logLevel,EventId eventId,TState state,Exception? exception,Func<TState,Exception?,string> formatter)
    {
        if(logLevel!=LogLevel.Warning)throw new InvalidOperationException("Unexpected diagnostic severity");
        var fields=(IEnumerable<KeyValuePair<string,object?>>)(object)state!;
        Entries.Add(new(eventId,formatter(state,exception),exception,fields.ToDictionary(pair=>pair.Key,pair=>pair.Value)));
    }
}
sealed class TestEnvironment : IHostEnvironment
{
    public string EnvironmentName { get; set; } = Environments.Development;
    public string ApplicationName { get; set; } = "Store.Payment.Checks";
    public string ContentRootPath { get; set; } = ".";
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
}
