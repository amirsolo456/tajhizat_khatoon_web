using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Store.Services.Payments;

public enum ZarinpalMode { Disabled, Sandbox, Live, ZibalLive }
public enum ZarinpalRequestState { Disabled, InvalidInput, Rejected, Indeterminate, ReadyToRedirect }
public enum ZarinpalVerifyState { Disabled, InvalidInput, Rejected, Indeterminate, Verified, AlreadyVerified }
public enum ZarinpalCallbackHint { Invalid, NotSuccessful, VerifyRequired }
public enum ZarinpalInquiryStatus : byte { Verified=1, Paid=2, InBank=3, Failed=4, Reversed=5 }
public sealed record ZarinpalInquiryResult(ZarinpalInquiryStatus? Status=null,int? ProviderCode=null);

public sealed record ZarinpalRequestResult(
    ZarinpalRequestState State, int? ProviderCode = null, string? Authority = null, Uri? Redirect = null);

public sealed record ZarinpalVerifyResult(
    ZarinpalVerifyState State, int? ProviderCode = null, long? Reference = null, long? VerifiedAmountIrr = null);

// Intentionally not registered in the application's service container at 011-A.
// Unknown/invalid active settings throw a sanitized error; no settings can
// enable checkout or bypass the rehearsal policy until 011-B is implemented.
public sealed class ZarinpalGatewaySettings
{
    internal string? MerchantId { get; }
    internal Uri? GatewayOrigin { get; }
    public ZarinpalMode Mode { get; }
    public Uri? CallbackUri { get; }

    private ZarinpalGatewaySettings(
        ZarinpalMode mode, string? merchantId = null, Uri? gatewayOrigin = null, Uri? callbackUri = null)
    {
        Mode = mode;
        MerchantId = merchantId;
        GatewayOrigin = gatewayOrigin;
        CallbackUri = callbackUri;
    }

    public static ZarinpalGatewaySettings Read(IConfiguration configuration, IHostEnvironment environment)
    {
        var section = configuration.GetSection("Payments:Zarinpal");
        return Parse(section["Mode"], section["MerchantId"], section["CallbackOrigin"],
            environment.IsDevelopment(), environment.IsProduction());
    }

    internal static ZarinpalGatewaySettings Parse(
        string? modeValue, string? merchantId, string? callbackOrigin, bool development, bool production)
    {
        // Missing configuration and the explicit Disabled mode never make HTTP requests.
        if (modeValue is null or "Disabled") return new(ZarinpalMode.Disabled);
        ZarinpalMode mode = modeValue switch
        {
            "Sandbox" when development && !production => ZarinpalMode.Sandbox,
            "Live" when production && !development => ZarinpalMode.Live,
            _ => throw new InvalidOperationException("Zarinpal mode is invalid for this environment.")
        };

        if (merchantId is null || merchantId.Length != 36 ||
            !Guid.TryParseExact(merchantId, "D", out var merchant) || merchant == Guid.Empty)
            throw new InvalidOperationException("Zarinpal merchant identifier is missing or invalid.");

        if (string.IsNullOrEmpty(callbackOrigin) ||
            callbackOrigin.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '\\' or '%') ||
            !Uri.TryCreate(callbackOrigin, UriKind.Absolute, out var callback) ||
            callback.Scheme != Uri.UriSchemeHttps || callback.UserInfo.Length != 0 ||
            callback.AbsolutePath != "/" || callback.Query.Length != 0 || callback.Fragment.Length != 0)
            throw new InvalidOperationException("Zarinpal callback origin must be an absolute HTTPS origin.");

        // Do not trust Host/X-Forwarded-Host, an incoming callback URL, or a redirect
        // returned by a provider. The canonical production domain is fixed.
        if (mode == ZarinpalMode.Live &&
            (!callback.IdnHost.Equals("ariadamkhatoon.com", StringComparison.OrdinalIgnoreCase) || !callback.IsDefaultPort))
            throw new InvalidOperationException("Zarinpal live callback origin must be the canonical store domain.");
        if (mode == ZarinpalMode.Sandbox && !callback.IsLoopback)
            throw new InvalidOperationException("Zarinpal sandbox callback origin must be local HTTPS.");

        var gatewayOrigin = new Uri(mode == ZarinpalMode.Live
            ? "https://payment.zarinpal.com/"
            : "https://sandbox.zarinpal.com/");
        return new(mode, merchant.ToString("D"), gatewayOrigin,
            new Uri(callback, "/payments/zarinpal/callback"));
    }
}

// 011-A: transport only. No DB mutations, inventory operations, HTTP handlers,
// browser callback result acceptance, logging of provider payloads, or retries.
// The amount and authority passed to this adapter MUST come from a persisted
// payment attempt tied to an order (011-B), never from client-supplied values.
public sealed class ZarinpalGateway : IDisposable
{
    // Current published provider upper bound: 100,000,000 toman = 1,000,000,000 IRR.
    // The provider may enforce stricter minimums or merchant-specific limits.
    public const long MaximumAmountIrr = 1_000_000_000L;
    private const int MaxResponseBytes = 32 * 1024;
    private readonly ZarinpalGatewaySettings settings;
    private readonly HttpClient http;
    private readonly TimeSpan requestTimeout;

    public ZarinpalGateway(ZarinpalGatewaySettings settings)
        : this(settings, new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false
        }, TimeSpan.FromSeconds(15)) { }

    // Only the offline test assembly can substitute an in-memory handler.
    internal ZarinpalGateway(ZarinpalGatewaySettings settings, HttpMessageHandler handler, TimeSpan requestTimeout)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(handler);
        if (requestTimeout <= TimeSpan.Zero || requestTimeout > TimeSpan.FromMinutes(1))
            throw new ArgumentOutOfRangeException(nameof(requestTimeout));
        this.settings = settings;
        this.requestTimeout = requestTimeout;
        http = new HttpClient(handler, disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
    }

    private bool Active => settings.Mode != ZarinpalMode.Disabled;

    internal static bool ValidAmount(long amountIrr) => amountIrr is > 0 and <= MaximumAmountIrr;
    private static bool ValidOrderNumber(string? orderNumber) =>
        orderNumber is { Length: 35 } && orderNumber.StartsWith("KH-", StringComparison.Ordinal) &&
        orderNumber.Skip(3).All(c => c is >= '0' and <= '9' or >= 'A' and <= 'F');

    internal static bool ValidAuthority(ZarinpalMode mode, string? authority) =>
        mode==ZarinpalMode.ZibalLive?ZibalGateway.ValidTrack(authority):
        (mode is ZarinpalMode.Live or ZarinpalMode.Sandbox) &&
        authority is { Length: 36 } &&
        authority[0] == (mode == ZarinpalMode.Live ? 'A' : 'S') &&
        authority.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'Z' or >= 'a' and <= 'z');

    // The hint is syntactic only. Even a matching OK callback requires server
    // verification; NOK may arrive from anyone and is never proof a charge failed.
    public ZarinpalCallbackHint ClassifyCallback(string? status, string? callbackAuthority, string? storedAuthority)
    {
        if (!ValidAuthority(settings.Mode, storedAuthority) ||
            !string.Equals(callbackAuthority, storedAuthority, StringComparison.Ordinal))
            return ZarinpalCallbackHint.Invalid;
        return status switch
        {
            "OK" => ZarinpalCallbackHint.VerifyRequired,
            "NOK" => ZarinpalCallbackHint.NotSuccessful,
            _ => ZarinpalCallbackHint.Invalid
        };
    }

    public async Task<ZarinpalRequestResult> RequestAsync(
        long orderTotalIrr, string? orderNumber, CancellationToken cancellationToken = default)
    {
        if (!Active) return new(ZarinpalRequestState.Disabled);
        if (!ValidAmount(orderTotalIrr) || !ValidOrderNumber(orderNumber))
            return new(ZarinpalRequestState.InvalidInput);

        var reply = await SendAsync("pg/v4/payment/request.json", new
        {
            merchant_id = settings.MerchantId,
            amount = orderTotalIrr,
            currency = "IRR",
            description = "Khatoon order " + orderNumber,
            callback_url = settings.CallbackUri!.AbsoluteUri,
            // No phone/email/card metadata. Manual provider verification keeps
            // settlement under the future durable order-attempt coordinator.
            metadata = new { order_id = orderNumber, auto_verify = false }
        }, cancellationToken);
        if (reply is null) return new(ZarinpalRequestState.Indeterminate);
        if (reply.Code < 0) return new(ZarinpalRequestState.Rejected, reply.Code);
        if (reply.Code != 100 || !ValidAuthority(settings.Mode, reply.Authority) || !MatchesEcho(reply, orderTotalIrr))
            return new(ZarinpalRequestState.Indeterminate, reply.Code);

        // A provider-supplied redirect URL is never accepted. Only a strictly
        // validated authority can be appended to one of the two documented hosts.
        var redirect = new Uri(settings.GatewayOrigin!, "pg/StartPay/" + reply.Authority);
        return new(ZarinpalRequestState.ReadyToRedirect, reply.Code, reply.Authority, redirect);
    }

    public async Task<ZarinpalVerifyResult> VerifyAsync(
        long storedOrderTotalIrr, string? storedAuthority, CancellationToken cancellationToken = default)
    {
        if (!Active) return new(ZarinpalVerifyState.Disabled);
        if (!ValidAmount(storedOrderTotalIrr) || !ValidAuthority(settings.Mode, storedAuthority))
            return new(ZarinpalVerifyState.InvalidInput);

        // Verification API always receives the original IRR total and authority.
        // Status/amount/ref_id received from the browser cannot be substituted here.
        var reply = await SendAsync("pg/v4/payment/verify.json", new
        {
            merchant_id = settings.MerchantId,
            amount = storedOrderTotalIrr,
            authority = storedAuthority
        }, cancellationToken);
        if (reply is null) return new(ZarinpalVerifyState.Indeterminate);
        if (reply.Code < 0) return new(ZarinpalVerifyState.Rejected, reply.Code);
        if (!MatchesEcho(reply, storedOrderTotalIrr) ||
            (reply.Authority is not null && !string.Equals(reply.Authority, storedAuthority, StringComparison.Ordinal)))
            return new(ZarinpalVerifyState.Indeterminate, reply.Code);
        if (reply.Code == 101)
            // May be a previous verification whose local commit failed: never
            // present this as a new verified payment. Reconcile durable state.
            return new(ZarinpalVerifyState.AlreadyVerified, reply.Code, reply.Reference);
        if (reply.Code == 100 && reply.Reference is > 0)
            return new(ZarinpalVerifyState.Verified, reply.Code, reply.Reference, storedOrderTotalIrr);

        return new(ZarinpalVerifyState.Indeterminate, reply.Code);
    }

    // Official inquiry is status-only, never authorization to mark paid.
    // No reversal/refund endpoint is implemented.
    public async Task<ZarinpalInquiryResult> InquiryAsync(string? storedAuthority,CancellationToken cancellationToken=default)
    {
        if(!Active||settings.Mode!=ZarinpalMode.Live||!ValidAuthority(settings.Mode,storedAuthority))return new();
        var reply=await SendAsync("pg/v4/payment/inquiry.json",new{merchant_id=settings.MerchantId,authority=storedAuthority},cancellationToken);
        if(reply is null||reply.Code!=100||reply.ReportedAmountIrr is not null||reply.ReportedCurrency is not null||reply.Reference is not null||(reply.Authority is not null&&!string.Equals(reply.Authority,storedAuthority,StringComparison.Ordinal)))return new();
        var status=reply.TransactionStatus switch
        {
            "VERIFIED" => ZarinpalInquiryStatus.Verified,
            "PAID" => ZarinpalInquiryStatus.Paid,
            "IN_BANK" => ZarinpalInquiryStatus.InBank,
            "FAILED" => ZarinpalInquiryStatus.Failed,
            "REVERSED" => ZarinpalInquiryStatus.Reversed,
            _ => (ZarinpalInquiryStatus?)null
        };
        return status is null?new():new(status,100);
    }

    private sealed record ProviderReply(int Code, string? Authority, long? Reference,
        long? ReportedAmountIrr = null, string? ReportedCurrency = null,string? TransactionStatus=null);

    private static bool MatchesEcho(ProviderReply reply, long expectedAmountIrr) =>
        (reply.ReportedAmountIrr is null || reply.ReportedAmountIrr == expectedAmountIrr) &&
        (reply.ReportedCurrency is null || reply.ReportedCurrency == "IRR");

    private async Task<ProviderReply?> SendAsync(
        string relativePath, object payload, CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(requestTimeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(settings.GatewayOrigin!, relativePath))
            {
                Content = JsonContent.Create(payload)
            };
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token);

            // Never follow redirects. An HTTP 3xx, even with a success-looking
            // body, cannot represent a trusted gateway result.
            if ((int)response.StatusCode is >= 300 and < 400 ||
                response.Content.Headers.ContentLength is > MaxResponseBytes)
                return null;

            await using var stream = await response.Content.ReadAsStreamAsync(deadline.Token);
            var buffer = new byte[MaxResponseBytes + 1];
            int length = 0;
            while (length < buffer.Length)
            {
                var count = await stream.ReadAsync(buffer.AsMemory(length), deadline.Token);
                if (count == 0) break;
                length += count;
            }
            if (length == 0 || length > MaxResponseBytes) return null;

            using var document = JsonDocument.Parse(buffer.AsMemory(0, length),
                new JsonDocumentOptions { MaxDepth = 12 });
            return ParseReply(document.RootElement, response.IsSuccessStatusCode);
        }
        // Timeout or network/protocol failure may mean that a remote side effect
        // occurred. Classify as unknown, never retry automatically. Caller
        // cancellation remains cancellation, rather than a false rejection.
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return null; }
        catch (HttpRequestException) { return null; }
        catch (IOException) { return null; }
        catch (JsonException) { return null; }
    }

    private static bool UniqueObject(JsonElement value) =>
        value.ValueKind == JsonValueKind.Object &&
        value.EnumerateObject().Select(p => p.Name).Distinct(StringComparer.Ordinal).Count() ==
        value.EnumerateObject().Count();

    private static int? ReadCode(JsonElement value) =>
        value.ValueKind == JsonValueKind.Object &&
        value.TryGetProperty("code", out var code) &&
        code.ValueKind == JsonValueKind.Number && code.TryGetInt32(out int parsed) ? parsed : null;

    private static ProviderReply? ParseReply(JsonElement root, bool httpSuccess)
    {
        // Successful responses must have an unambiguous numeric data.code and
        // an empty errors array. Non-empty errors never coexist with success.
        if (!UniqueObject(root) || !root.TryGetProperty("errors", out var errors))
            return null;
        bool hasData = root.TryGetProperty("data", out var data);
        if (hasData && data.ValueKind == JsonValueKind.Object && !UniqueObject(data))
            return null;
        if (errors.ValueKind == JsonValueKind.Object && !UniqueObject(errors))
            return null;

        var code = hasData ? ReadCode(data) : null;
        var errorCode = ReadCode(errors);
        bool noErrors = errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() == 0;
        if (errorCode is < 0 && (code is null || code == errorCode))
            return new(errorCode.Value, null, null);
        if (code is < 0 && noErrors)
            return new(code.Value, null, null);
        if (!httpSuccess || !noErrors || code is null || code <= 0 ||
            !hasData || data.ValueKind != JsonValueKind.Object)
            return null;

        string? authority = null;
        if (data.TryGetProperty("authority", out var token))
        {
            if (token.ValueKind != JsonValueKind.String) return null;
            authority = token.GetString();
        }
        long? reportedAmount = null;
        if (data.TryGetProperty("amount", out var amount))
        {
            if (amount.ValueKind != JsonValueKind.Number || !amount.TryGetInt64(out long valueIrr)) return null;
            reportedAmount = valueIrr;
        }
        string? reportedCurrency = null;
        if (data.TryGetProperty("currency", out var currency))
        {
            if (currency.ValueKind != JsonValueKind.String) return null;
            reportedCurrency = currency.GetString();
        }
        long? reference = data.TryGetProperty("ref_id", out var refId) &&
            refId.ValueKind == JsonValueKind.Number && refId.TryGetInt64(out long value) && value > 0
            ? value : null;

        // Never expose or persist provider message/card_pan/card_hash or raw body.
        string? status=null;
        if(data.TryGetProperty("status",out var statusValue))
        {
            if(statusValue.ValueKind!=JsonValueKind.String)return null;
            status=statusValue.GetString();
        }
        return new(code.Value, authority, reference, reportedAmount, reportedCurrency,status);
    }

    public void Dispose() => http.Dispose();
}
