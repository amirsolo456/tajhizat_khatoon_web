using Microsoft.AspNetCore.WebUtilities;

namespace Store;

public record Pagination(int Page, int TotalPages, string Path, string? Query = null, bool? Published = null)
{
    public string Url(int page)
    {
        var result = QueryHelpers.AddQueryString(Path, "p", page.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (!string.IsNullOrWhiteSpace(Query)) result = QueryHelpers.AddQueryString(result, "q", Query);
        if (Published.HasValue) result = QueryHelpers.AddQueryString(result, "published", Published.Value ? "true" : "false");
        return result;
    }
}
