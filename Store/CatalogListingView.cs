namespace Store;

public sealed record CatalogListingView(CatalogPage? Result, string Term, Category? Category, bool IsCategory);
