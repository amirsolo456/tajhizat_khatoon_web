namespace Store;

// Presentation model only; the quantities and prices have already been calculated by PricingService.
public sealed record ProductQuotePresentation(CatalogVariantInfo Selected,PriceQuote? Quote,string? Error,int Quantity);
