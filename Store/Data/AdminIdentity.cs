using Microsoft.AspNetCore.Identity;

namespace Store.Data;

public sealed class AdminUser : IdentityUser<long>
{
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginUtc { get; set; }
}

public sealed class AdminRole : IdentityRole<long> { }