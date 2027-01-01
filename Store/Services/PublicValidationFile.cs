using System.Text;
namespace Store.Services;

/// <summary>One approved public verification resource, never a general file server.</summary>
public static class PublicValidationFile
{
    private const string Name="10830197.txt";
    private const int MaxBytes=4096;
    public static async Task<IResult> ReadAsync(HttpContext context,IWebHostEnvironment environment,CancellationToken ct)
    {
        context.Response.Headers.CacheControl="no-store";
        context.Response.Headers["X-Robots-Tag"]="noindex,nofollow";
        context.Response.Headers["X-Content-Type-Options"]="nosniff";
        string? root=null;
        if(environment.IsProduction()&&OperatingSystem.IsWindows())
            root=@"C:\KhatoonData\PublicValidation";
        else if(environment.IsDevelopment()&&Environment.GetEnvironmentVariable("CI")=="true"&&
            Environment.GetEnvironmentVariable("KHATOON_INTEGRATION_TEST")=="disposable-ci"&&
            Environment.GetEnvironmentVariable("RUNNER_TEMP") is {Length:>0} runner&&Path.IsPathFullyQualified(runner))
            root=Path.Combine(runner,"khatoon-public-validation");
        if(root is null)return Results.NotFound();
        try
        {
            for(DirectoryInfo? dir=new(root);dir is not null;dir=dir.Parent)
                if(!dir.Exists||(dir.Attributes&FileAttributes.ReparsePoint)!=0)return Results.NotFound();
            var file=new FileInfo(Path.Combine(root,Name));
            if(!file.Exists||(file.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Directory))!=0||
               file.Length is <=0 or >MaxBytes)return Results.NotFound();
            await using var stream=new FileStream(file.FullName,FileMode.Open,FileAccess.Read,FileShare.Read,4096,true);
            if(stream.Length is <=0 or >MaxBytes)return Results.NotFound();
            var bytes=new byte[(int)stream.Length];
            await stream.ReadExactlyAsync(bytes,ct);
            if(stream.ReadByte()!=-1)return Results.NotFound();
            var text=new UTF8Encoding(false,true).GetString(bytes);
            if(string.IsNullOrWhiteSpace(text)||text.Any(c=>char.IsControl(c)&&c is not ('\r' or '\n' or '\t')))
                return Results.NotFound();
            return Results.Bytes(bytes,"text/plain; charset=utf-8");
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException)
        {return Results.NotFound();}
    }
}
