# Phase 006 changed files

Compared to the approved stabilization/core-005 tip `ad461d49167240c8ca457310a6c79a97be6f48d7`. All changes are on feature/admin-catalog-006. The full diff is available in Git; historical migrations remain intact.

Total paths: 132

## Application services, entities, and migrations

- `Store/ActionButton.cs`
- `Store/AdminComponentModels.cs`
- `Store/Catalog.cs`
- `Store/Data/Entities.cs`
- `Store/Data/KhatoonDbContext.cs`
- `Store/Migrations/20261230181300_AddProductVideos.Designer.cs`
- `Store/Migrations/20261230181300_AddProductVideos.cs`
- `Store/Migrations/KhatoonDbContextModelSnapshot.cs`
- `Store/Pagination.cs`
- `Store/Program.cs`
- `Store/Services/CatalogAdminService.cs`
- `Store/Services/CatalogMediaService.cs`
- `Store/Services/CatalogMetadataService.cs`
- `Store/Services/EfCatalog.cs`
- `Store/Services/InventoryQueryService.cs`
- `Store/Services/InventoryService.cs`
- `Store/Services/MediaStorage.cs`
- `Store/Services/PriceTierAdminService.cs`
- `Store/Services/PricingService.cs`
- `Store/Services/ProductVideoService.cs`
- `Store/Services/VariantAdminService.cs`
- `Store/Services/VariantAttributesService.cs`
- `Store/Services/VideoReferences.cs`
- `Store/Services/VideoStorage.cs`
- `Store/Services/WarehouseAdminService.cs`
- `Store/Store.csproj`

## Admin / storefront pages and shared controls

- `Store/Pages/Account/Login.cshtml.cs`
- `Store/Pages/Admin/Attributes.cshtml`
- `Store/Pages/Admin/Attributes.cshtml.cs`
- `Store/Pages/Admin/Attributes/Values.cshtml`
- `Store/Pages/Admin/Attributes/Values.cshtml.cs`
- `Store/Pages/Admin/Brands.cshtml`
- `Store/Pages/Admin/Brands.cshtml.cs`
- `Store/Pages/Admin/Categories.cshtml`
- `Store/Pages/Admin/Categories.cshtml.cs`
- `Store/Pages/Admin/Index.cshtml`
- `Store/Pages/Admin/Index.cshtml.cs`
- `Store/Pages/Admin/Inventory.cshtml`
- `Store/Pages/Admin/Inventory.cshtml.cs`
- `Store/Pages/Admin/Inventory/Adjust.cshtml`
- `Store/Pages/Admin/Inventory/Adjust.cshtml.cs`
- `Store/Pages/Admin/Inventory/Movements.cshtml`
- `Store/Pages/Admin/Inventory/Movements.cshtml.cs`
- `Store/Pages/Admin/Inventory/Warehouses.cshtml`
- `Store/Pages/Admin/Inventory/Warehouses.cshtml.cs`
- `Store/Pages/Admin/Media/Index.cshtml`
- `Store/Pages/Admin/Media/Index.cshtml.cs`
- `Store/Pages/Admin/Media/Video.cshtml`
- `Store/Pages/Admin/Media/Video.cshtml.cs`
- `Store/Pages/Admin/MetadataPageModel.cs`
- `Store/Pages/Admin/Pricing.cshtml`
- `Store/Pages/Admin/Pricing.cshtml.cs`
- `Store/Pages/Admin/Pricing/Tiers.cshtml`
- `Store/Pages/Admin/Pricing/Tiers.cshtml.cs`
- `Store/Pages/Admin/Products.cshtml`
- `Store/Pages/Admin/Products.cshtml.cs`
- `Store/Pages/Admin/Products/Attributes.cshtml`
- `Store/Pages/Admin/Products/Attributes.cshtml.cs`
- `Store/Pages/Admin/Products/Create.cshtml`
- `Store/Pages/Admin/Products/Create.cshtml.cs`
- `Store/Pages/Admin/Products/Edit.cshtml`
- `Store/Pages/Admin/Products/Edit.cshtml.cs`
- `Store/Pages/Admin/Products/Specifications.cshtml`
- `Store/Pages/Admin/Products/Specifications.cshtml.cs`
- `Store/Pages/Admin/Products/Variants.cshtml`
- `Store/Pages/Admin/Products/Variants.cshtml.cs`
- `Store/Pages/Category.cshtml`
- `Store/Pages/Components.cshtml`
- `Store/Pages/Index.cshtml`
- `Store/Pages/Product.cshtml`
- `Store/Pages/Shared/_AdminButton.cshtml`
- `Store/Pages/Shared/_AdminCheckbox.cshtml`
- `Store/Pages/Shared/_AdminConfirmationDialog.cshtml`
- `Store/Pages/Shared/_AdminFilterBar.cshtml`
- `Store/Pages/Shared/_AdminImageGallery.cshtml`
- `Store/Pages/Shared/_AdminImageUploader.cshtml`
- `Store/Pages/Shared/_AdminLayout.cshtml`
- `Store/Pages/Shared/_AdminMediaEditorForm.cshtml`
- `Store/Pages/Shared/_AdminModal.cshtml`
- `Store/Pages/Shared/_AdminNumberField.cshtml`
- `Store/Pages/Shared/_AdminPriceField.cshtml`
- `Store/Pages/Shared/_AdminRadio.cshtml`
- `Store/Pages/Shared/_AdminSearchableSelect.cshtml`
- `Store/Pages/Shared/_AdminSelect.cshtml`
- `Store/Pages/Shared/_AdminTableRowActions.cshtml`
- `Store/Pages/Shared/_AdminTextArea.cshtml`
- `Store/Pages/Shared/_AdminTextField.cshtml`
- `Store/Pages/Shared/_AdminToggle.cshtml`
- `Store/Pages/Shared/_AdminValidationSummary.cshtml`
- `Store/Pages/Shared/_AdminVideoEditorForm.cshtml`
- `Store/Pages/Shared/_BrandCard.cshtml`
- `Store/Pages/Shared/_Button.cshtml`
- `Store/Pages/Shared/_CategoryCard.cshtml`
- `Store/Pages/Shared/_Checkbox.cshtml`
- `Store/Pages/Shared/_Dropdown.cshtml`
- `Store/Pages/Shared/_InventoryFilter.cshtml`
- `Store/Pages/Shared/_Media.cshtml`
- `Store/Pages/Shared/_MetadataAdmin.cshtml`
- `Store/Pages/Shared/_Modal.cshtml`
- `Store/Pages/Shared/_NumberField.cshtml`
- `Store/Pages/Shared/_ProductCard.cshtml`
- `Store/Pages/Shared/_ProductEditor.cshtml`
- `Store/Pages/Shared/_RadioButton.cshtml`
- `Store/Pages/Shared/_TextField.cshtml`
- `Store/Pages/_ViewImports.cshtml`
- `Store/TagHelpers/AdminComponentsTagHelpers.cs`

## Asset sources and generated styles

- `Store/wwwroot/admin.css`
- `Store/wwwroot/admin.js`
- `Store/wwwroot/product-gallery.js`
- `Store/wwwroot/theme.css`
- `design/store.css`

## Tests and CI

- `.github/workflows/store-verification.yml`
- `checks/Store.Checks/InventorySqlChecks.cs`
- `checks/Store.Checks/Program.cs`
- `checks/Store.Checks/SecuritySqlChecks.cs`
- `checks/catalog-admin-006a.mjs`
- `checks/catalog-admin-006b.mjs`
- `checks/catalog-admin-006c.mjs`
- `checks/catalog-admin-006d.mjs`
- `checks/catalog-admin-006e.mjs`
- `checks/catalog-browser-006f.mjs`
- `checks/catalog-security-006f.mjs`
- `checks/catalog-video-006e.mjs`

## Documentation and configuration

- `README.md`
- `Store/appsettings.Development.json`
- `docs/architecture/ARCHITECTURE.md`
- `docs/architecture/DESIGN_SYSTEM.md`
- `docs/deployment/MIGRATION_SAFETY.md`
- `docs/deployment/PRODUCT_VIDEO_SETUP.md`
- `docs/deployment/REHEARSAL_006.md`
- `docs/phases/006-CATALOG-ADMIN.md`
- `docs/phases/006-CHANGED-FILES.md`
