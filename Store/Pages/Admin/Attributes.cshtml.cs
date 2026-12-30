using Store.Services;
namespace Store.Pages.Admin;
public sealed class AttributesModel(CatalogMetadataService service) : Store.Pages.Admin.MetadataPageModel(service)
{
    public override MetadataKind Kind=>MetadataKind.Attribute;
    public override string PagePath=>"/admin/attributes";
    public override string Heading=>"تعریف ویژگی‌ها";
}
