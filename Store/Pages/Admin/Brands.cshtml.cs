using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Store.Data;
namespace Store.Pages.Admin;
public sealed class BrandsModel(KhatoonDbContext db) : PageModel { public IReadOnlyList<Row> Items { get; private set; } = []; public async Task OnGetAsync(CancellationToken ct) => Items = await db.Brands.AsNoTracking().OrderBy(x => x.Name).Select(x => new Row(x.Name, x.Slug, x.Country, x.IsActive && !x.IsArchived)).ToListAsync(ct); public record Row(string Name, string Slug, string? Country, bool Active); }
