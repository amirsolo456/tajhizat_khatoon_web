using Store.Services;
namespace Store.Pages.Admin.Attributes;
public sealed class ValuesModel(CatalogMetadataService service) : Store.Pages.Admin.MetadataPageModel(service)
{
    public override MetadataKind Kind=>MetadataKind.AttributeValue;
    public override string PagePath=>"/admin/attributes/values";
    public override string Heading=>"مقادیر ویژگی";
}
