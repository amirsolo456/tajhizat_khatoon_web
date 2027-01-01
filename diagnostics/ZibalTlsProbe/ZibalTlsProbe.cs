using System;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading.Tasks;
Console.WriteLine("Runtime: " + RuntimeInformation.FrameworkDescription);
Console.WriteLine("Identity: " + (OperatingSystem.IsWindows() ? WindowsIdentity.GetCurrent().Name : Environment.UserName));
Console.WriteLine("Public HTTPS root GET only; no credentials, no redirect, no body.");
await Probe(false);
await Probe(true);
static async Task Probe(bool explicitOnline)
{
    using var handler = new HttpClientHandler { AllowAutoRedirect = false };
    if (explicitOnline) handler.CheckCertificateRevocationList = true;
    var label = explicitOnline ? "explicit-online" : "production-default";
    Console.WriteLine($"{label}: effective revocation = {handler.CheckCertificateRevocationList}");
    using var client = new HttpClient(handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(15) };
    try
    {
        using var response = await client.GetAsync("https://gateway.zibal.ir/", HttpCompletionOption.ResponseHeadersRead);
        Console.WriteLine($"{label}: TLS/HTTP successful, status {(int)response.StatusCode}");
    }
    catch (Exception ex)
    {
        for (Exception? e = ex; e != null; e = e.InnerException)
        {
            var m = e.Message;
            var tag = m.Contains("RevocationStatusUnknown", StringComparison.OrdinalIgnoreCase) ? "RevocationStatusUnknown"
                : m.Contains("OfflineRevocation", StringComparison.OrdinalIgnoreCase) ? "OfflineRevocation"
                : m.Contains("UntrustedRoot", StringComparison.OrdinalIgnoreCase) ? "UntrustedRoot"
                : m.Contains("PartialChain", StringComparison.OrdinalIgnoreCase) ? "PartialChain"
                : m.Contains("NotTimeValid", StringComparison.OrdinalIgnoreCase) ? "NotTimeValid"
                : m.Contains("Revoked", StringComparison.OrdinalIgnoreCase) ? "Revoked"
                : m.Contains("RemoteCertificateNameMismatch", StringComparison.OrdinalIgnoreCase) ? "RemoteCertificateNameMismatch"
                : "unclassified";
            Console.WriteLine($"{label}: {e.GetType().Name} HRESULT=0x{e.HResult:X8} {tag}");
            if (e is HttpRequestException h) Console.WriteLine($"{label}: HttpRequestError={h.HttpRequestError}");
        }
    }
}
