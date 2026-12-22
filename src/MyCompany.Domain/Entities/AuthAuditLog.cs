namespace MyCompany.Domain.Entities;

/// <summary>
/// Non-sensitive authentication security audit event types.
/// </summary>
public enum AuthAuditEventType
{
    LoginSucceeded = 1,
    LoginFailedInvalidCredentials = 2,
    LoginFailedIneligible = 3,
    LoginLockedOut = 4,
    LoginAmbiguousIdentifier = 5,
    SessionRefreshed = 6,
    RefreshFailedInvalidOrExpired = 7,
    RefreshTokenReuseDetected = 8,
    RefreshFailedIneligible = 9
}

/// <summary>
/// Persisted non-sensitive authentication audit record.
/// </summary>
public sealed class AuthAuditLog
{
    public Guid Id { get; set; }
    public AuthAuditEventType EventType { get; set; }
    public DateTimeOffset OccurredAtUtc { get; set; }
    public Guid? UserId { get; set; }
    public Guid? SessionId { get; set; }
    public string Outcome { get; set; } = string.Empty;
    public string? CorrelationId { get; set; }
    public string? ClientIpHash { get; set; }
    public string? Detail { get; set; }
}
