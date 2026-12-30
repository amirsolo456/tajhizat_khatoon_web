namespace Store;

public sealed record AdminField(string Name, string Label, string? Value = null, string Type = "text", string? Placeholder = null, bool Required = false, string? HelpText = null);
public sealed record AdminOption(string Value, string Label, bool Selected = false, bool Disabled = false);
public sealed record AdminSelectModel(string Name, string Label, IReadOnlyList<AdminOption> Options, string? Value = null, bool Required = false);
public sealed record AdminStatus(string Label, string CssClass = "");
public sealed record AdminNotice(string Message, string Kind = "info");
public sealed record AdminPageStatus(string Title, string Description);
