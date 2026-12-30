using Store.Services;
namespace Store.Pages.Admin;
public sealed class BrandsModel(CatalogMetadataService service) : Store.Pages.Admin.MetadataPageModel(service)
{
    public override MetadataKind Kind=>MetadataKind.Brand;
    public override string PagePath=>"/admin/brands";
    public override string Heading=>"برندها";
}
