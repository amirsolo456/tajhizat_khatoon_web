using System.Text;
using System.Text.RegularExpressions;

namespace Store.Services;

public static partial class CatalogRules
{
    public const long MaxToman = long.MaxValue / 10;
    public const int MaxPageSize = 100;
    public static int PageSize(int value) => Math.Clamp(value, 1, MaxPageSize);
    public static int Page(int value) => Math.Max(value, 1);
    public static long TomanToIrr(long amount) =>
        amount is >= 0 and <= MaxToman ? checked(amount * 10) : throw new ArgumentOutOfRangeException(nameof(amount));

    public static string SearchText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var text = value.Trim().Normalize(NormalizationForm.FormKC).Replace('ي', 'ی').Replace('ى', 'ی').Replace('ك', 'ک');
        var result = new StringBuilder(text.Length);
        foreach (var ch in text)
            result.Append(ch is >= '۰' and <= '۹' ? (char)('0' + ch - '۰')
                : ch is >= '٠' and <= '٩' ? (char)('0' + ch - '٠') : ch);
        var normalized = result.ToString();
        return normalized.Length <= 200 ? normalized : normalized[..200];
    }

    public static string PersianDigits(string value) =>
        new(value.Select(c => c is >= '0' and <= '9' ? (char)('۰' + c - '0') : c).ToArray());
    public static string ArabicDigits(string value) =>
        new(value.Select(c => c is >= '0' and <= '9' ? (char)('٠' + c - '0') : c).ToArray());

    public static string Slug(string? value) => SearchText(value).ToLowerInvariant();
    public static bool IsValidSlug(string value) =>
        value.Length is > 0 and <= 200 && SlugPattern().IsMatch(value);
    public static string Sku(string? value) => SearchText(value).ToUpperInvariant();
    public static bool IsValidSku(string value) => value.Length is > 0 and <= 200 && SkuPattern().IsMatch(value);

    [GeneratedRegex(@"^[\p{L}\p{Nd}]+(?:-[\p{L}\p{Nd}]+)*$")]
    private static partial Regex SlugPattern();

    [GeneratedRegex(@"^[A-Z0-9][A-Z0-9._-]*$")]
    private static partial Regex SkuPattern();
}
