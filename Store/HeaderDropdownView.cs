namespace Store;
public enum HeaderDropdownKind { Category, Account }
/// <summary>One native disclosure and glass panel; only the item list varies.</summary>
public sealed record HeaderDropdownView(HeaderDropdownKind Kind,IReadOnlyList<Category>? Categories=null,string? AccountDisplayName=null);
public sealed record HeaderAccountView(bool IsAuthenticated,string? DisplayName);
