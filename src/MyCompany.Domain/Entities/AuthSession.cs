namespace MyCompany.Domain.Entities;

/// <summary>
/// Bounded server-side authentication session created upon successful login.
/// </summary>
public sealed class AuthSession
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public int SecurityVersion { get; set; }
    public bool RememberMe { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset MaxExpiresAtUtc { get; set; }
    public DateTimeOffset? RevokedAtUtc { get; set; }
    public string? RevocationReason { get; set; }
    public DateTimeOffset? LastRefreshedAtUtc { get; set; }

    public ICollection<RefreshToken> RefreshTokens { get; set; } = new List<RefreshToken>();

    public bool IsValidAt(DateTimeOffset now) =>
        !RevokedAtUtc.HasValue && MaxExpiresAtUtc > now;
}
