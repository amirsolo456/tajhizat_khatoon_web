using System.Globalization;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.RateLimiting;

namespace Store.Services.Payments;

internal static class LivePaymentEndpoints
{
    private static void Private(HttpContext context)
    {
        context.Response.Headers.CacheControl="private, no-store";
        context.Response.Headers["Referrer-Policy"]="no-referrer";
        context.Response.Headers["X-Robots-Tag"]="noindex, nofollow";
    }
    private static bool Canonical(HttpContext context)=>context.Request.IsHttps&&
        context.Request.Host.Host.Equals("ariadamkhatoon.com",StringComparison.OrdinalIgnoreCase)&&context.Request.Host.Port is null or 443;

    // Only the strictly validated receipt path may appear in a failed start
    // redirect. The receipt independently authorizes its owner and reads durable
    // order/payment state; this query flag is presentation-only.
    internal static IResult StartResponse(string? number,CoordinatorResult result)
    {
        if(result.Outcome==CoordinatorOutcome.AuthorityReady&&ZarinpalGateway.ValidAuthority(result.Mode,result.Authority))
            return Results.Redirect(result.Mode==ZarinpalMode.ZibalLive?ZibalGateway.Redirect(result.Authority!).AbsoluteUri:"https://payment.zarinpal.com/pg/StartPay/"+result.Authority);
        if(result.Outcome==CoordinatorOutcome.NotFound)return Results.NotFound();
        if(number is not {Length:35}||!number.StartsWith("KH-",StringComparison.Ordinal)||
            !number.Skip(3).All(c=>c is >= '0' and <= '9' or >= 'A' and <= 'F'))return Results.BadRequest();
        return Results.Redirect("/cart/order/"+number+"?paymentStartFailed=true");
    }

    internal static void Map(WebApplication app)
    {
        app.MapPost("/payments/zarinpal/start",async (HttpContext context,PaymentRuntime runtime,LivePaymentOperations operations,IAntiforgery antiforgery)=>
        {
            Private(context);
            if(!runtime.Initiation||!Canonical(context))return Results.NotFound();
            var auth=await context.AuthenticateAsync(CustomerPhoneAuth.Scheme);
            if(!auth.Succeeded||auth.Principal is null||!long.TryParse(auth.Principal.FindFirst(CustomerPhoneAuth.CustomerClaim)?.Value,
                NumberStyles.None,CultureInfo.InvariantCulture,out var owner)||owner<=0)return Results.Unauthorized();
            if(!runtime.AllowsCustomer(owner))return Results.NotFound();
            context.User=auth.Principal;
            if(context.Request.ContentType?.Split(';',2)[0]!="application/x-www-form-urlencoded"||context.Request.ContentLength is >4096)
                return Results.BadRequest();
            var feature=context.Features.Get<IHttpMaxRequestBodySizeFeature>();
            if(feature is {IsReadOnly:false})feature.MaxRequestBodySize=4096;
            try{await antiforgery.ValidateRequestAsync(context);}
            catch(AntiforgeryValidationException){return Results.BadRequest();}
            var form=await context.Request.ReadFormAsync(context.RequestAborted);
            if(!form.TryGetValue("Number",out var number)||number.Count!=1||form.Keys.Any(x=>x is not ("Number" or "__RequestVerificationToken")))
                return Results.BadRequest();
            var result=await operations.Coordinator().StartAsync(owner,number[0],context.RequestAborted);
            return StartResponse(number[0],result);
        }).RequireAuthorization("CustomerOnly").RequireRateLimiting("payment-start");
        app.MapGet(DormantPaymentEndpoints.CallbackPath,async (HttpContext context,PaymentRuntime runtime,LivePaymentOperations operations)=>
        {
            Private(context);
            if(!runtime.Reconciliation||!Canonical(context))return Results.NotFound();
            if(context.Request.QueryString.Value?.Length is >256||
                DormantPaymentEndpoints.ParseCallback(context.Request.Query) is not {} callback)return Results.BadRequest();
            if(callback.Verify)await operations.Coordinator().ReconcileAsync(callback.Authority,context.RequestAborted);
            return Results.Redirect("/customer/orders");
        }).RequireRateLimiting("payment-callback");
        app.MapGet("/payments/zibal/callback",async (HttpContext context,PaymentRuntime runtime,LivePaymentOperations operations)=>
        {
            Private(context);
            if(!runtime.Reconciliation||!Canonical(context))return Results.NotFound();
            if(context.Request.QueryString.Value?.Length is >256||ZibalGateway.ParseCallback(context.Request.Query) is not {} callback)return Results.BadRequest();
            if(callback.Verify)await operations.Coordinator().ReconcileAsync(callback.Authority,context.RequestAborted,ZarinpalMode.ZibalLive);
            return Results.Redirect("/customer/orders");
        }).RequireRateLimiting("payment-callback");
    }
}
