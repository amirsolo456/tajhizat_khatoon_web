using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services;

public enum MetadataKind { Category, Brand, Attribute, AttributeValue, Specification }

public sealed class MetadataInput
{
    public string Name { get; set; } = "";
    public string Slug { get; set; } = "";
    public string? Description { get; set; }
    public string? Country { get; set; }
    public long? ParentId { get; set; }
    public int SortOrder { get; set; }
    public string? Value { get; set; }
    public string? Unit { get; set; }
    public long Revision { get; set; }
}

public sealed class MetadataRow
{
    public long Id { get; init; }
    public string Name { get; init; } = "";
    public string? Slug { get; init; }
    public string? Description { get; init; }
    public string? Country { get; init; }
    public long? ParentId { get; init; }
    public string? ParentName { get; init; }
    public int SortOrder { get; init; }
    public string? Value { get; init; }
    public string? Unit { get; init; }
    public string? MediaReference { get; init; }
    public bool Active { get; init; }
    public bool Archived { get; init; }
    public DateTime ModifiedUtc { get; init; }
    public string Status => Archived ? "archived" : Active ? "published" : "inactive";
    public MetadataInput ToInput() => new() { Name = Name, Slug = Slug ?? "", Description = Description, Country = Country,
        ParentId = ParentId, SortOrder = SortOrder, Value = Value, Unit = Unit, Revision = ModifiedUtc.Ticks };
}
public sealed record MetadataPage(IReadOnlyList<MetadataRow> Rows, int Number, int TotalPages);
public sealed record MetadataScope(string Name, bool Archived, bool Active);

/// <summary>Catalog reference administration. All changes are scoped, validated, and non-destructive.</summary>
public sealed class CatalogMetadataService(KhatoonDbContext db)
{
    private IQueryable<MetadataRow> Query(MetadataKind kind, long? scopeId) => kind switch
    {
        MetadataKind.Category => db.Categories.AsNoTracking().Select(x => new MetadataRow { Id=x.Id,Name=x.DisplayName,Slug=x.Slug,Description=x.Description,ParentId=x.ParentId,ParentName=x.Parent==null?null:x.Parent.DisplayName,SortOrder=x.SortOrder,MediaReference=x.ImageReference,Active=x.IsActive,Archived=x.IsArchived,ModifiedUtc=x.ModifiedUtc }),
        MetadataKind.Brand => db.Brands.AsNoTracking().Select(x => new MetadataRow { Id=x.Id,Name=x.Name,Slug=x.Slug,Description=x.Description,Country=x.Country,MediaReference=x.LogoReference,SortOrder=0,Active=x.IsActive,Archived=x.IsArchived,ModifiedUtc=x.ModifiedUtc }),
        MetadataKind.Attribute => db.AttributeDefinitions.AsNoTracking().Select(x => new MetadataRow { Id=x.Id,Name=x.Name,Slug=x.Slug,SortOrder=0,Active=x.IsActive,Archived=x.IsArchived,ModifiedUtc=x.ModifiedUtc }),
        MetadataKind.AttributeValue => db.AttributeValues.AsNoTracking().Where(x=>x.AttributeDefinitionId==scopeId).Select(x=>new MetadataRow { Id=x.Id,Name=x.Value,Slug=null,SortOrder=0,Active=x.IsActive,Archived=x.IsArchived,ModifiedUtc=x.ModifiedUtc }),
        MetadataKind.Specification => db.ProductSpecifications.AsNoTracking().Where(x=>x.ProductId==scopeId).Select(x=>new MetadataRow { Id=x.Id,Name=x.Name,Slug=null,SortOrder=0,Value=x.Value,Unit=x.Unit,Active=x.IsActive,Archived=x.IsArchived,ModifiedUtc=x.ModifiedUtc }),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
    public async Task<MetadataPage> ListAsync(MetadataKind kind,long? scopeId,string? search,string? status,int number,CancellationToken ct)
    {
        const int size=20;
        var q=Query(kind,scopeId);
        var term=CatalogRules.SearchText(search);
        if(term.Length>0) q=q.Where(x=>x.Name.Replace("ي","ی").Replace("ك","ک").Contains(term)||(x.Slug!=null&&x.Slug.Contains(term)));
        q=status switch {"active"=>q.Where(x=>x.Active&&!x.Archived),"inactive"=>q.Where(x=>!x.Active&&!x.Archived),"archived"=>q.Where(x=>x.Archived),_=>q};
        var pages=Math.Max(1,(int)Math.Ceiling((double)await q.CountAsync(ct)/size));
        number=Math.Clamp(number,1,pages);
        return new(await q.OrderBy(x=>x.SortOrder).ThenBy(x=>x.Name).ThenBy(x=>x.Id).Skip((number-1)*size).Take(size).ToListAsync(ct),number,pages);
    }
    public Task<MetadataRow?> FindAsync(MetadataKind kind,long? scopeId,long id,CancellationToken ct)=>Query(kind,scopeId).SingleOrDefaultAsync(x=>x.Id==id,ct);
    public async Task<MetadataScope?> ScopeAsync(MetadataKind kind,long? scopeId,CancellationToken ct)=>kind switch
    {
        MetadataKind.AttributeValue=>await db.AttributeDefinitions.AsNoTracking().Where(x=>x.Id==scopeId).Select(x=>new MetadataScope(x.Name,x.IsArchived,x.IsActive)).SingleOrDefaultAsync(ct),
        MetadataKind.Specification=>await db.Products.AsNoTracking().Where(x=>x.Id==scopeId).Select(x=>new MetadataScope(x.PersianName,x.IsArchived,x.IsActive)).SingleOrDefaultAsync(ct),
        _=>new MetadataScope("",false,true)
    };
    public async Task<IReadOnlyList<AdminCatalogOption>> ParentsAsync(long? id,CancellationToken ct)=>await db.Categories.AsNoTracking().Where(x=>x.Id!=id&&!x.IsArchived&&x.IsActive).OrderBy(x=>x.SortOrder).ThenBy(x=>x.DisplayName).Select(x=>new AdminCatalogOption(x.Id,x.DisplayName,true)).ToListAsync(ct);

    private async Task<AuditedEntity?> EntityAsync(MetadataKind kind,long? scopeId,long id,CancellationToken ct)=>kind switch
    {
        MetadataKind.Category=>await db.Categories.SingleOrDefaultAsync(x=>x.Id==id,ct),
        MetadataKind.Brand=>await db.Brands.SingleOrDefaultAsync(x=>x.Id==id,ct),
        MetadataKind.Attribute=>await db.AttributeDefinitions.SingleOrDefaultAsync(x=>x.Id==id,ct),
        MetadataKind.AttributeValue=>await db.AttributeValues.SingleOrDefaultAsync(x=>x.Id==id&&x.AttributeDefinitionId==scopeId,ct),
        MetadataKind.Specification=>await db.ProductSpecifications.SingleOrDefaultAsync(x=>x.Id==id&&x.ProductId==scopeId,ct),
        _=>null
    };
    private static AuditedEntity New(MetadataKind kind,long? scopeId)=>kind switch
    {
        MetadataKind.Category=>new Store.Data.Category(), MetadataKind.Brand=>new Brand(), MetadataKind.Attribute=>new AttributeDefinition(),
        MetadataKind.AttributeValue=>new AttributeValue{AttributeDefinitionId=scopeId!.Value},
        MetadataKind.Specification=>new ProductSpecification{ProductId=scopeId!.Value}, _=>throw new ArgumentOutOfRangeException(nameof(kind))
    };
    private static string? Clean(string? value)=>string.IsNullOrWhiteSpace(value)?null:value.Trim();
    private static string Normalize(string value)=>value.Trim().Normalize().Replace('ي','ی').Replace('ى','ی').Replace('ك','ک');

    private async Task<bool> ValidParentAsync(long? id,long? parentId,CancellationToken ct)
    {
        if(parentId is null) return true;
        var graph=await db.Categories.AsNoTracking().Select(x=>new {x.Id,x.ParentId,x.IsActive,x.IsArchived}).ToDictionaryAsync(x=>x.Id,ct);
        var seen=new HashSet<long>(); if(id.HasValue)seen.Add(id.Value);
        for(var next=parentId;next.HasValue;)
        {
            if(!seen.Add(next.Value)||!graph.TryGetValue(next.Value,out var item)||!item.IsActive||item.IsArchived)return false;
            next=item.ParentId;
        }
        return true;
    }
    public async Task<CatalogAdminResult> SaveAsync(MetadataKind kind,long? scopeId,long? id,MetadataInput input,CancellationToken ct)
    {
        try
        {
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            var scope=await ScopeAsync(kind,scopeId,ct);
            if(scope is null||scope.Archived)return CatalogAdminResult.Reject("","مرجع پیدا نشد یا بایگانی شده است.");
            var entity=id.HasValue?await EntityAsync(kind,scopeId,id.Value,ct):null;
            if(id.HasValue&&(entity is null||entity.IsArchived||entity.ModifiedUtc.Ticks!=input.Revision))return CatalogAdminResult.Reject("","رکورد تغییر کرده یا بایگانی شده است. صفحه را دوباره باز کنید.");
            var name=Clean(input.Name); var slug=CatalogRules.Slug(input.Slug);
            var errors=new List<CatalogAdminError>();void Error(string field,string message)=>errors.Add(new(field,message));
            if(name is null||name.Length>200)Error(nameof(input.Name),"نام ضروری و حداکثر ۲۰۰ نویسه است.");
            if(input.Description?.Length>4000)Error(nameof(input.Description),"توضیحات حداکثر ۴۰۰۰ نویسه است.");
            if(input.Country?.Length>200)Error(nameof(input.Country),"نام کشور حداکثر ۲۰۰ نویسه است.");
            if(kind is MetadataKind.Category or MetadataKind.Brand or MetadataKind.Attribute)
            {
                if(!CatalogRules.IsValidSlug(slug)||(input.Slug?.Length??0)>200)Error(nameof(input.Slug),"نامک معتبر و حداکثر ۲۰۰ نویسه وارد کنید.");
                // Category URLs are stable. Other metadata slugs are not storefront routes.
                if(entity is Store.Data.Category category&&category.Slug!=input.Slug)Error(nameof(input.Slug),"برای حفظ نشانی دسته، نامک قابل تغییر نیست.");
                if(await Query(kind,scopeId).AnyAsync(x=>x.Slug==slug&&x.Id!=id,ct))Error(nameof(input.Slug),"این نامک قبلاً ثبت شده است.");
            }
            if(kind==MetadataKind.Category)
            {
                if(input.SortOrder<0)Error(nameof(input.SortOrder),"ترتیب باید صفر یا بیشتر باشد.");
                if(!await ValidParentAsync(id,input.ParentId,ct))Error(nameof(input.ParentId),"دسته والد نامعتبر، غیرفعال یا موجب حلقه است.");
            }
            if(kind==MetadataKind.AttributeValue&&name is not null)
            {
                var normalized=Normalize(name);
                var values=await db.AttributeValues.AsNoTracking().Where(x=>x.AttributeDefinitionId==scopeId&&x.Id!=id).Select(x=>x.Value).ToListAsync(ct);
                if(values.Any(x=>Normalize(x)==normalized))Error(nameof(input.Name),"این مقدار قبلاً برای همین ویژگی تعریف شده است.");
            }
            if(kind==MetadataKind.Specification)
            {
                if(string.IsNullOrWhiteSpace(input.Value)||input.Value!.Length>1000)Error(nameof(input.Value),"مقدار ضروری و حداکثر ۱۰۰۰ نویسه است.");
                if(input.Unit?.Length>200)Error(nameof(input.Unit),"واحد حداکثر ۲۰۰ نویسه است.");
                if(name is not null)
                {
                    var names=await db.ProductSpecifications.AsNoTracking().Where(x=>x.ProductId==scopeId&&!x.IsArchived&&x.Id!=id).Select(x=>x.Name).ToListAsync(ct);
                    if(names.Any(x=>Normalize(x)==Normalize(name)))Error(nameof(input.Name),"این مشخصه قبلاً برای محصول ثبت شده است.");
                }
            }
            if(errors.Count>0)return new(null,errors);
            if(entity is null){entity=New(kind,scopeId);if(kind==MetadataKind.AttributeValue&&!scope.Active)entity.IsActive=false;db.Add(entity);}
            switch(entity)
            {
                case Store.Data.Category c:c.DisplayName=name!;if(!id.HasValue)c.Slug=slug;c.Description=Clean(input.Description);c.ParentId=input.ParentId;c.SortOrder=input.SortOrder;break;
                case Brand b:b.Name=name!;b.Slug=slug;b.Country=Clean(input.Country);b.Description=Clean(input.Description);break;
                case AttributeDefinition a:a.Name=name!;a.Slug=slug;break;
                case AttributeValue v:v.Value=name!;break;
                case ProductSpecification s:s.Name=name!;s.Value=Clean(input.Value)!;s.Unit=Clean(input.Unit);break;
            }
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return CatalogAdminResult.Ok(entity.Id);
        }
        catch(DbUpdateException){return CatalogAdminResult.Reject("","ذخیره انجام نشد. مقدار تکراری یا تغییر همزمان را بررسی کنید.");}
        catch(SqlException){return CatalogAdminResult.Reject("","ذخیره انجام نشد. دوباره تلاش کنید.");}
    }
    public async Task<CatalogAdminResult> TransitionAsync(MetadataKind kind,long? scopeId,long id,long revision,string action,CancellationToken ct)
    {
        try
        {
            await using var tx=await db.Database.BeginTransactionAsync(IsolationLevel.Serializable,ct);
            var scope=await ScopeAsync(kind,scopeId,ct);var entity=await EntityAsync(kind,scopeId,id,ct);
            if(scope is null||scope.Archived||entity is null||entity.ModifiedUtc.Ticks!=revision)return CatalogAdminResult.Reject("","رکورد تغییر کرده یا در دسترس نیست.");
            if(entity is Store.Data.Category c)
            {
                if((action is "deactivate" or "archive")&&await db.Categories.AnyAsync(x=>x.ParentId==id&&x.IsActive&&!x.IsArchived,ct))return CatalogAdminResult.Reject("","ابتدا زیر‌دسته‌های فعال را جابه‌جا یا غیرفعال کنید.");
                if(action=="activate"&&!await ValidParentAsync(id,c.ParentId,ct))return CatalogAdminResult.Reject("","ابتدا دسته والد را فعال کنید.");
            }
            if(kind==MetadataKind.AttributeValue&&action=="activate"&&!scope.Active)return CatalogAdminResult.Reject("","ابتدا تعریف ویژگی را فعال کنید.");
            if(entity is ProductSpecification spec&&action=="restore")
            {
                var names=await db.ProductSpecifications.AsNoTracking().Where(x=>x.ProductId==scopeId&&x.Id!=id&&!x.IsArchived).Select(x=>x.Name).ToListAsync(ct);
                if(names.Any(x=>Normalize(x)==Normalize(spec.Name)))return CatalogAdminResult.Reject("","مشخصه هم‌نام وجود دارد؛ ابتدا آن را بایگانی کنید.");
            }
            switch(action)
            {
                case "activate" when !entity.IsArchived&&!entity.IsActive:entity.IsActive=true;break;
                case "deactivate" when !entity.IsArchived&&entity.IsActive:entity.IsActive=false;break;
                case "archive" when !entity.IsArchived:entity.IsArchived=true;entity.IsActive=false;break;
                case "restore" when entity.IsArchived:entity.IsArchived=false;entity.IsActive=false;break;
                default:return CatalogAdminResult.Reject("","این عملیات در وضعیت فعلی مجاز نیست.");
            }
            // Never remove links, variant attributes, inventory or referenced records.
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return CatalogAdminResult.Ok(id);
        }
        catch(DbUpdateException){return CatalogAdminResult.Reject("","تغییر وضعیت انجام نشد. دوباره تلاش کنید.");}
        catch(SqlException){return CatalogAdminResult.Reject("","تغییر وضعیت انجام نشد. دوباره تلاش کنید.");}
    }
}
