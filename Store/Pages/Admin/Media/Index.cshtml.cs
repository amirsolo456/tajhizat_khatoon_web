using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Services;

namespace Store.Pages.Admin.Media;

[RequestSizeLimit(MediaStorage.MaximumRequestBytes)]
[RequestFormLimits(MultipartBodyLengthLimit=MediaStorage.MaximumBytes)]
public sealed class IndexModel(CatalogMediaService media,ProductVideoService videos) : PageModel
{
    public string Kind {get;private set;}="";
    public long Id {get;private set;}
    public MediaEditor Editor {get;private set;}=null!;
    public IReadOnlyList<VideoRow> Videos {get;private set;}=[];
    [BindProperty] public MediaInput Input {get;set;}=new();
    [TempData] public string? Notice {get;set;}
    [TempData] public string? Failure {get;set;}
    public string Back=>Kind switch {"product"=>$"/admin/products/edit/{Id}","category"=>$"/admin/categories?editId={Id}",_=>$"/admin/brands?editId={Id}"};
    private async Task<bool> LoadAsync(string kind,long id,CancellationToken ct)
    {
        if(!CatalogMediaService.ValidKind(kind))return false;
        Kind=kind;Id=id;var editor=await media.GetAsync(kind,id,ct);
        if(editor is null)return false;
        Editor=editor;if(kind=="product")Videos=await videos.ListAsync(id,ct);return true;
    }
    public async Task<IActionResult> OnGetAsync(string kind,long id,CancellationToken ct)=>await LoadAsync(kind,id,ct)?Page():NotFound();
    public async Task<IActionResult> OnPostSaveAsync(string kind,long id,CancellationToken ct)=>await ChangeAsync(kind,id,false,ct);
    public async Task<IActionResult> OnPostRemoveAsync(string kind,long id,CancellationToken ct)=>await ChangeAsync(kind,id,true,ct);
    private async Task<IActionResult> ChangeAsync(string kind,long id,bool remove,CancellationToken ct)
    {
        if(!await LoadAsync(kind,id,ct))return NotFound();
        if(!ModelState.IsValid)return BadRequest();
        var result=await media.SaveAsync(kind,id,Input,remove,ct);
        if(result.Succeeded)Notice=remove?"تصویر از نمایش خارج شد.":"تصویر ذخیره شد.";
        else Failure=result.Errors[0].Message;
        return RedirectToPage(new {kind,id});
    }
}
