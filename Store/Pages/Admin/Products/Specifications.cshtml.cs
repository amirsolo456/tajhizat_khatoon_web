using Store.Services;
namespace Store.Pages.Admin.Products;
public sealed class SpecificationsModel(CatalogMetadataService service) : Store.Pages.Admin.MetadataPageModel(service)
{
    public override MetadataKind Kind=>MetadataKind.Specification;
    public override string PagePath=>"/admin/products/specifications";
    public override string Heading=>"مشخصات فنی محصول";
}
