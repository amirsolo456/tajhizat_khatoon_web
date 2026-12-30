using Store.Services;
namespace Store.Pages.Admin;
public sealed class CategoriesModel(CatalogMetadataService service) : Store.Pages.Admin.MetadataPageModel(service)
{
    public override MetadataKind Kind=>MetadataKind.Category;
    public override string PagePath=>"/admin/categories";
    public override string Heading=>"دسته‌بندی‌ها";
}
