using System.Globalization;
using System.Text;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Store.Data;

namespace Store.Services;

public static class CustomerDisplayNameRules
{
    public const int MaximumLength=80;
    public const string Anonymous="مشتری خاتون";
    // A name (including Persian نیم‌فاصله), not a number, email, handle, markup or identifier.
    // Normalize only user-entered display labels; never turn private identity into consent.
    public static string? Normalize(string? raw)
    {
        if(string.IsNullOrWhiteSpace(raw)||raw.Length>MaximumLength*2||raw.Any(char.IsControl))return null;
        string text;
        try{text=raw.Trim().Normalize(NormalizationForm.FormC);}
        catch(ArgumentException){return null;}
        text=string.Join(' ',text.Split(' ',StringSplitOptions.RemoveEmptyEntries));
        if(text.Length>MaximumLength)return null;
        int letters=0;
        foreach(var rune in text.EnumerateRunes())
        {
            if(Rune.IsLetter(rune)){letters++;continue;}
            if(Rune.GetUnicodeCategory(rune) is UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark)continue;
            if(rune.Value is ' ' or '-' or '\'' or 0x2019 or 0x200C)continue;
            return null;
        }
        // Reject unanchored separators/combining marks at both ends.
        if(letters<2||!Rune.IsLetter(text.EnumerateRunes().First()))return null;
        var last=text.EnumerateRunes().Last();
        if(!Rune.IsLetter(last)&&Rune.GetUnicodeCategory(last) is not (UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark))return null;
        return text;
    }

    // Public review module must call this with CURRENT explicit consent only.
    // Private Name, Phone and primary key are deliberately not accepted.
    public static string PublicAttribution(string? displayName,DateTime? consentUtc)=>
        consentUtc.HasValue?Normalize(displayName)??Anonymous:Anonymous;
}

public sealed record CustomerDisplayNameSnapshot(string? DisplayName,DateTime? ConsentUtc,DateTime? DecisionUtc,string? PrivateName)
{
    public string Revision=>DecisionUtc?.Ticks.ToString(CultureInfo.InvariantCulture)??"";
}
public enum CustomerDisplayNameOutcome { Saved, Invalid, Conflict, Forbidden }
public sealed record CustomerDisplayNameResult(CustomerDisplayNameOutcome Outcome,string Message);

public sealed class CustomerDisplayNameService(KhatoonDbContext db)
{
    public Task<CustomerDisplayNameSnapshot?> ReadOwnerAsync(long id,CancellationToken ct)=>
        db.Customers.AsNoTracking().Where(c=>c.Id==id&&c.IsActive)
            .Select(c=>new CustomerDisplayNameSnapshot(c.DisplayName,c.DisplayNameConsentUtc,c.DisplayNameDecisionUtc,c.Name))
            .SingleOrDefaultAsync(ct);

    // Header only requires this label. No private name, phone or identity is selected.
    public async Task<string?> ReadHeaderAsync(long id,CancellationToken ct)=>
        CustomerDisplayNameRules.Normalize(await db.Customers.AsNoTracking().Where(c=>c.Id==id&&c.IsActive)
            .Select(c=>c.DisplayName).SingleOrDefaultAsync(ct));

    public Task<CustomerDisplayNameResult> CompleteFirstAsync(long id,string? raw,bool consent,bool skip,CancellationToken ct)
        =>UpdateAsync(id,skip?null:raw,!skip&&consent,null,allowEmpty:skip,ct);

    public Task<CustomerDisplayNameResult> ChangeAsync(long id,string? raw,bool consent,string? revision,CancellationToken ct)
    {
        DateTime? expected=null;
        if(!string.IsNullOrEmpty(revision))
        {
            if(!long.TryParse(revision,NumberStyles.None,CultureInfo.InvariantCulture,out var ticks)||ticks<=0||ticks>DateTime.MaxValue.Ticks)
                return Task.FromResult(new CustomerDisplayNameResult(CustomerDisplayNameOutcome.Conflict,"صفحه را دوباره باز کنید."));
            expected=new DateTime(ticks,DateTimeKind.Utc);
        }
        return UpdateAsync(id,raw,consent,expected,allowEmpty:true,ct);
    }

    private async Task<CustomerDisplayNameResult> UpdateAsync(long id,string? raw,bool consent,DateTime? expected,bool allowEmpty,CancellationToken ct)
    {
        if(id<=0)return new(CustomerDisplayNameOutcome.Forbidden,"حساب مشتری فعال نیست.");
        var label=CustomerDisplayNameRules.Normalize(raw);
        if(label is null&&(!allowEmpty||!string.IsNullOrWhiteSpace(raw)||consent))
            return new(CustomerDisplayNameOutcome.Invalid,"نام نمایشی دو تا ۸۰ نویسه از حروف و فاصله باشد؛ شماره تماس، پیوند و علامت نامعتبر مجاز نیست.");
        try
        {
            var now=DateTime.UtcNow;
            if(expected is DateTime previous&&now<=previous)
            {
                if(previous==DateTime.MaxValue)return new(CustomerDisplayNameOutcome.Conflict,"صفحه را دوباره باز کنید.");
                now=previous.AddTicks(1);
            }
            DateTime? publication=consent&&label is not null?now:null;
            // Atomic compare-and-update: no stale onboarding or another browser tab
            // can overwrite a later choice; private Name/contact fields untouched.
            var changed=await db.Customers.Where(c=>c.Id==id&&c.IsActive&&c.DisplayNameDecisionUtc==expected)
                .ExecuteUpdateAsync(setters=>setters.SetProperty(c=>c.DisplayName,label)
                    .SetProperty(c=>c.DisplayNameConsentUtc,publication)
                    .SetProperty(c=>c.DisplayNameDecisionUtc,(DateTime?)now)
                    .SetProperty(c=>c.ModifiedUtc,now),ct);
            if(changed==1)return new(CustomerDisplayNameOutcome.Saved,"نام نمایشی ذخیره شد.");
            if(!await db.Customers.AsNoTracking().AnyAsync(c=>c.Id==id&&c.IsActive,ct))
                return new(CustomerDisplayNameOutcome.Forbidden,"حساب مشتری فعال نیست.");
            return new(CustomerDisplayNameOutcome.Conflict,"اطلاعات حساب همزمان تغییر کرده است؛ صفحه را دوباره باز کنید.");
        }
        catch(DbUpdateException){return new(CustomerDisplayNameOutcome.Conflict,"ذخیره نام نمایشی انجام نشد.");}
        catch(SqlException){return new(CustomerDisplayNameOutcome.Conflict,"ذخیره نام نمایشی انجام نشد.");}
    }
}
