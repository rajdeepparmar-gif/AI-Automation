namespace MyCompany.Domain.Entities;

/// <summary>
/// Registered application user account.
/// </summary>
public sealed class User
{
    public Guid Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public string NormalizedUsername { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string NormalizedEmail { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public int SecurityVersion { get; set; } = 1;
    public bool IsActive { get; set; } = true;
    public bool IsDeleted { get; set; }
    public int FailedLoginCount { get; set; }
    public DateTimeOffset? FailedLoginWindowStartUtc { get; set; }
    public DateTimeOffset? LockoutEndUtc { get; set; }
    public DateTimeOffset? LastLoginAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];

    public ICollection<AuthSession> Sessions { get; set; } = new List<AuthSession>();

    public bool IsLockedOut(DateTimeOffset now) =>
        LockoutEndUtc.HasValue && LockoutEndUtc.Value > now;

    public bool IsEligible(DateTimeOffset now) =>
        IsActive && !IsDeleted && !IsLockedOut(now);
}
