using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Services;

namespace Store.Pages.Admin;

public abstract class MetadataPageModel(CatalogMetadataService service) : PageModel
{
    public abstract MetadataKind Kind { get; }
    public abstract string PagePath { get; }
    public abstract string Heading { get; }
    [BindProperty(SupportsGet=true)] public long? ScopeId { get; set; }
    [BindProperty(SupportsGet=true)] public long? EditId { get; set; }
    [BindProperty(SupportsGet=true,Name="q")] public string? Query { get; set; }
    [BindProperty(SupportsGet=true)] public string? Status { get; set; }
    [BindProperty(SupportsGet=true,Name="p")] public int PageNumber { get; set; }=1;
    [BindProperty] public MetadataInput Input { get; set; }=new();
    [TempData] public string? Notice { get; set; }
    [TempData] public string? Failure { get; set; }
    public MetadataScope Scope { get; private set; }=new("",false,true);
    public MetadataPage Listing { get; private set; }=new([],1,1);
    public MetadataRow? Selected { get; private set; }
    public IReadOnlyList<AdminCatalogOption> Parents { get; private set; }=[];
    public string Title=>string.IsNullOrEmpty(Scope.Name)?Heading:$"{Heading} · {Scope.Name}";
    public bool CanEdit=>!Scope.Archived;
    private async Task<bool> LoadAsync(bool fill,CancellationToken ct)
    {
        var scope=await service.ScopeAsync(Kind,ScopeId,ct);if(scope is null)return false;Scope=scope;
        Listing=await service.ListAsync(Kind,ScopeId,Query,Status,PageNumber,ct);PageNumber=Listing.Number;
        if(EditId.HasValue)
        {
            Selected=await service.FindAsync(Kind,ScopeId,EditId.Value,ct);if(Selected is null)return false;
            if(fill)Input=Selected.ToInput();
        }
        if(Kind==MetadataKind.Category)Parents=await service.ParentsAsync(EditId,ct);
        return true;
    }
    public async Task<IActionResult> OnGetAsync(CancellationToken ct)=>await LoadAsync(true,ct)?Page():NotFound();
    public async Task<IActionResult> OnPostSaveAsync(CancellationToken ct)
    {
        if(!await LoadAsync(false,ct))return NotFound();
        if(!ModelState.IsValid)return Page();
        var result=await service.SaveAsync(Kind,ScopeId,EditId,Input,ct);
        if(result.Succeeded){Notice="اطلاعات ذخیره شد.";return RedirectToPage(new {scopeId=ScopeId});}
        foreach(var error in result.Errors)ModelState.AddModelError(error.Field.Length==0?"":"Input."+error.Field,error.Message);
        return Page();
    }
    public async Task<IActionResult> OnPostTransitionAsync(long id,long revision,string action,CancellationToken ct)
    {
        if(!ModelState.IsValid)return BadRequest();
        var result=await service.TransitionAsync(Kind,ScopeId,id,revision,action,ct);
        if(result.Succeeded)Notice="وضعیت تغییر کرد.";else Failure=result.Errors[0].Message;
        return RedirectToPage(new {scopeId=ScopeId,q=Query,status=Status,p=PageNumber});
    }
    public string Link(long? editId=null)=>Microsoft.AspNetCore.WebUtilities.QueryHelpers.AddQueryString(PagePath,
        new Dictionary<string,string?>{{"scopeId",ScopeId?.ToString()},{"editId",editId?.ToString()}});
}
