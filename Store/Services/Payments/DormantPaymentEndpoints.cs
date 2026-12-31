using System.Globalization;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Store.Services.Payments;

// NOT called by Store.Program. The only mapper is the in-process disposable
// test host. No configuration can expose these endpoints in the public app.
internal static class DormantPaymentEndpoints
{
    internal const string CallbackPath="/payments/zarinpal/callback";
    internal static (string Authority,bool Verify)? ParseCallback(IQueryCollection query)
    {
        if(query.Count!=2||!query.TryGetValue("Authority",out var a)||a.Count!=1||
           !query.TryGetValue("Status",out var s)||s.Count!=1||
           !query.Keys.Contains("Authority",StringComparer.Ordinal)||!query.Keys.Contains("Status",StringComparer.Ordinal)||
           !ZarinpalGateway.ValidAuthority(ZarinpalMode.Live,a[0])||s[0] is not ("OK" or "NOK"))return null;
        return (a[0]!,s[0]=="OK");
    }
    private static void Private(HttpContext context)
    {
        context.Response.Headers.CacheControl="private, no-store";
        context.Response.Headers["Referrer-Policy"]="no-referrer";
        context.Response.Headers["X-Robots-Tag"]="noindex, nofollow";
    }
    private static async Task<long?> Owner(HttpContext context)
    {
        var result=await context.AuthenticateAsync(CustomerPhoneAuth.Scheme);
        if(!result.Succeeded||result.Principal is null||!long.TryParse(result.Principal.FindFirst(CustomerPhoneAuth.CustomerClaim)?.Value,
            NumberStyles.None,CultureInfo.InvariantCulture,out var id)||id<=0)return null;
        context.User=result.Principal;
        return id;
    }
    internal static void MapFixture(IEndpointRouteBuilder endpoints,DormantLivePaymentCoordinator coordinator)
    {
        endpoints.MapPost("/payments/zarinpal/start",async (HttpContext context,IAntiforgery antiforgery)=>
        {
            Private(context);
            if(await Owner(context) is not long id)return Results.Unauthorized();
            if(!context.Request.HasFormContentType||context.Request.ContentLength is >4096)return Results.BadRequest();
            try{await antiforgery.ValidateRequestAsync(context);}
            catch(AntiforgeryValidationException){return Results.BadRequest();}
            var form=await context.Request.ReadFormAsync(context.RequestAborted);
            if(!form.TryGetValue("Number",out var n)||n.Count!=1||form.Keys.Any(x=>x is not ("Number" or "__RequestVerificationToken")))
                return Results.BadRequest();
            var result=await coordinator.StartAsync(id,n[0],context.RequestAborted);
            // Never use a location returned by provider/client. No response
            // from this fixture will actually be followed by the offline tests.
            if(result.Outcome==CoordinatorOutcome.AuthorityReady&&ZarinpalGateway.ValidAuthority(ZarinpalMode.Live,result.Authority))
                return Results.Redirect("https://payment.zarinpal.com/pg/StartPay/"+result.Authority);
            return result.Outcome switch
            {
                CoordinatorOutcome.NotFound=>Results.NotFound(),
                CoordinatorOutcome.Forbidden=>Results.StatusCode(403),
                _=>Results.Conflict()
            };
        });
        endpoints.MapGet(CallbackPath,async (HttpContext context)=>
        {
            Private(context);
            if(context.Request.QueryString.Value?.Length is >256)return Results.BadRequest();
            if(ParseCallback(context.Request.Query) is not {} callback)return Results.BadRequest();
            if(callback.Verify)await coordinator.ReconcileAsync(callback.Authority,context.RequestAborted);
            // NOK and malformed/unknown returns never change money or release stock.
            // Fixed destination only, no attack-controlled order/amount/receipt in URL.
            return Results.Redirect("/customer/orders");
        });
        endpoints.MapGet("/payments/receipt/{number}",async (HttpContext context,string number)=>
        {
            Private(context);
            if(await Owner(context) is not long id)return Results.Unauthorized();
            var receipt=await coordinator.ReceiptAsync(id,number,context.RequestAborted);
            return receipt is null?Results.NotFound():Results.Json(receipt);
        });
    }
}
