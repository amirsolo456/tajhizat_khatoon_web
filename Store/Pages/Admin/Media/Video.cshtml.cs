using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Services;

namespace Store.Pages.Admin.Media;

[RequestSizeLimit(VideoReferences.MaximumRequestBytes)]
[RequestFormLimits(MultipartBodyLengthLimit=VideoReferences.MaximumBytes)]
public sealed class VideoModel(ProductVideoService videos) : PageModel
{
    [BindProperty] public VideoInput Input {get;set;}=new();
    [TempData] public string? Notice {get;set;}
    [TempData] public string? Failure {get;set;}
    public IActionResult OnGet(long id)=>RedirectToPage("/Admin/Media/Index",new {kind="product",id});
    public Task<IActionResult> OnPostSaveAsync(long id,CancellationToken ct)=>ChangeAsync(id,false,ct);
    public Task<IActionResult> OnPostRemoveAsync(long id,CancellationToken ct)=>ChangeAsync(id,true,ct);
    private async Task<IActionResult> ChangeAsync(long id,bool remove,CancellationToken ct)
    {
        if(!ModelState.IsValid)return BadRequest();
        var result=await videos.ChangeAsync(id,Input,remove,ct);
        if(result.Succeeded)Notice=remove?"فیلم از نمایش خارج شد.":"فیلم ذخیره شد.";
        else Failure=result.Errors[0].Message;
        return RedirectToPage("/Admin/Media/Index",new {kind="product",id});
    }
}
