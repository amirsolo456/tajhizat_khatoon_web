using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Store.Data;
namespace Store.Pages.Admin;
public sealed class CategoriesModel(KhatoonDbContext db) : PageModel { public IReadOnlyList<Row> Items { get; private set; } = []; public async Task OnGetAsync(CancellationToken ct) => Items = await db.Categories.AsNoTracking().OrderBy(x => x.SortOrder).Select(x => new Row(x.DisplayName, x.Slug, x.IsActive && !x.IsArchived)).ToListAsync(ct); public record Row(string Name, string Slug, bool Active); }
