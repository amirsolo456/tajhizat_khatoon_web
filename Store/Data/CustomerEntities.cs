namespace Store.Data;

public sealed class Customer
{
    public long Id { get; set; }
    public string Phone { get; set; } = "";
    public string? Name { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime ModifiedUtc { get; set; } = DateTime.UtcNow;
    public bool IsActive { get; set; } = true;
}

public sealed class CustomerOtp
{
    public long Id { get; set; }
    public string Phone { get; set; } = "";
    public Guid ChallengeId { get; set; }
    public string? CodeHash { get; set; }
    public DateTime ExpiresUtc { get; set; }
    public DateTime LastSentUtc { get; set; }
    public DateTime WindowStartUtc { get; set; }
    public int SendCount { get; set; }
    public int FailedAttempts { get; set; }
}
