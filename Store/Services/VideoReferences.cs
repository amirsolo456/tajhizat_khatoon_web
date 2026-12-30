using System.Text.RegularExpressions;

namespace Store.Services;
public static partial class VideoReferences
{
    [GeneratedRegex(@"\A[a-f0-9]{32}(?:\.mp4|-poster\.png)\z",RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
    public static bool IsReference(string? reference)=>reference is not null&&Pattern().IsMatch(reference);
    public static string? PublicUrl(string? reference)=>IsReference(reference)?"/media/video/"+reference:null;
    public static string? AdminUrl(string? reference)=>IsReference(reference)?"/admin/media/video-file/"+reference:null;
    public const int MaximumBytes=60*1024*1024;
    public const int MaximumRequestBytes=MaximumBytes+128*1024;
}
