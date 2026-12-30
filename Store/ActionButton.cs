namespace Store;

public record ActionButton(string Label, string? Url = null, string Type = "submit",
    string? Click = null, string CssClass = "button", string? Confirmation = null);
