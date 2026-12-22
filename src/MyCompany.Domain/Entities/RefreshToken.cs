namespace MyCompany.Domain.Entities;

/// <summary>
/// Persisted refresh token verifier participating in single-use rotation and reuse detection.
/// </summary>
public sealed class RefreshToken
{
    public Guid Id { get; set; }
    public Guid SessionId { get; set; }
    public AuthSession? Session { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset ExpiresAtUtc { get; set; }
    public DateTimeOffset? ConsumedAtUtc { get; set; }
    public Guid? ReplacedByTokenId { get; set; }
    public DateTimeOffset? RevokedAtUtc { get; set; }

    public bool IsConsumedOrRevoked => ConsumedAtUtc.HasValue || RevokedAtUtc.HasValue;
}
