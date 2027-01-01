namespace Store;

public sealed record AdminField(string Name, string Label, string? Value = null, string Type = "text", string? Placeholder = null,
    bool Required = false, string? HelpText = null, string? Min = null, string? Max = null, bool ReadOnly = false, string? Direction = null,
    string? Id = null, bool Checked = false, string? Step = null, bool FormatThousands = false);
public sealed record AdminOption(string Value, string Label, bool Selected = false, bool Disabled = false);
public sealed record AdminSelectModel(string Name, string Label, IReadOnlyList<AdminOption> Options, string? Value = null,
    bool Required = false, bool Multiple = false, bool Searchable = false);
public sealed record AdminStatus(string Label, string CssClass = "");
public sealed record AdminNotice(string Message, string Kind = "info");
public sealed record AdminPageStatus(string Title, string Description);
public sealed record ProductEditorForm(Services.ProductEditorInput Input, IReadOnlyList<Services.AdminCatalogOption> Categories,
    IReadOnlyList<Services.AdminCatalogOption> Brands, bool IsEdit, IReadOnlyList<string> Skus);

public sealed record InventoryFilterModel(string? Query,long? WarehouseId,IReadOnlyList<Services.InventoryWarehouseOption> Warehouses,string? Value,bool Movements);
public sealed record AdminMediaEditorForm(string Kind,long Revision,bool Archived,bool Featured,Store.Services.MediaRow? Row=null,int SuggestedOrder=0);
public sealed record AdminVideoEditorForm(long ProductId,long Revision,bool Archived,Store.Services.VideoRow? Row=null,int SuggestedOrder=0);

public sealed record AdminModalModel(string Id,string Title,string Message,bool Confirmation=false);

// Shared shell for all product-specific editor pages; each page still owns its handlers.
public sealed record ProductWorkspace(long ProductId, string ProductName, string ActiveTab);
