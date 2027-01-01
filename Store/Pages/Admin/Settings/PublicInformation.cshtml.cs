using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Store.Services;

namespace Store.Pages.Admin.Settings;

[Authorize(Policy="AdminOnly")]
public sealed class PublicInformationModel(PublicInformationService information):PageModel
{
    public IReadOnlyList<PublicInformationLink> Pages {get;private set;}=[];
    public PublicInformationDefinition? Definition {get;private set;}
    public bool IsPublished {get;private set;}
    public bool Exists {get;private set;}
    public PublicInformationView? SavedPreview {get;private set;}
    [BindProperty]public PublicInformationInput Input {get;set;}=new();
    [TempData]public string? Notice {get;set;}
    public string? Error {get;private set;}
    public async Task<IActionResult> OnGetAsync(string? slug,CancellationToken ct)
    {
        if(slug is null){Pages=await information.ListAsync(ct);return Page();}
        Definition=PublicInformationCatalog.Find(slug);if(Definition is null)return NotFound();
        await ReadAsync(true,ct);return Page();
    }
    private async Task ReadAsync(bool replaceInput,CancellationToken ct)
    {
        var current=await information.ReadAsync(Definition!,false,ct);
        SavedPreview=current;Exists=current is not null;IsPublished=current?.IsPublished==true;
        if(replaceInput)Input=new(){Title=current?.Title,Summary=current?.Summary,Body=current?.Body,Revision=current?.Revision};
    }
    public Task<IActionResult> OnPostSaveDraftAsync(string? slug,CancellationToken ct)=>SaveAsync(slug,PublicInformationAction.SaveDraft,ct);
    public Task<IActionResult> OnPostPublishAsync(string? slug,CancellationToken ct)=>SaveAsync(slug,PublicInformationAction.Publish,ct);
    public Task<IActionResult> OnPostWithdrawAsync(string? slug,CancellationToken ct)=>SaveAsync(slug,PublicInformationAction.Withdraw,ct);
    private async Task<IActionResult> SaveAsync(string? slug,PublicInformationAction action,CancellationToken ct)
    {
        Definition=PublicInformationCatalog.Find(slug);if(Definition is null)return NotFound();
        if(!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier),out var adminId))return Forbid();
        await ReadAsync(false,ct);
        if(!ModelState.IsValid){Error="اطلاعات واردشده معتبر نیست.";Response.StatusCode=400;return Page();}
        var result=await information.SaveAsync(Definition,Input,action,adminId,ct);
        if(result.Outcome==PublicInformationOutcome.Saved){Notice=result.Message;return RedirectToPage(new{slug});}
        if(result.Outcome==PublicInformationOutcome.Forbidden)return Forbid();
        if(result.Outcome==PublicInformationOutcome.NotFound)return NotFound();
        Error=result.Message;
        Response.StatusCode=result.Outcome==PublicInformationOutcome.Conflict?409:400;
        // Never silently replace a stale revision with the current one and then permit overwriting.
        return Page();
    }
}
