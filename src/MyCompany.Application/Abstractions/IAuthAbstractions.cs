using MyCompany.Application.DTOs;
using MyCompany.Domain.Entities;

namespace MyCompany.Application.Abstractions;

public sealed record FailedAttemptOutcome(bool WasUpdated, bool TransitionedToLockedOut);

public sealed record LoginSuccessPersistenceRequest(
    Guid UserId,
    int ExpectedSecurityVersion,
    Guid SessionId,
    Guid RefreshTokenId,
    string RefreshTokenHash,
    bool RememberMe,
    DateTimeOffset NowUtc,
    DateTimeOffset SessionMaxExpiresAtUtc,
    AuthAuditLog AuditLog);

public interface IUserAuthRepository
{
    Task<IReadOnlyList<User>> FindByNormalizedIdentifierAsync(string normalizedIdentifier, CancellationToken ct);

    Task<FailedAttemptOutcome> RecordFailedAttemptAtomicallyAsync(
        Guid userId,
        DateTimeOffset nowUtc,
        int maxAttempts,
        TimeSpan observationWindow,
        TimeSpan lockoutDuration,
        CancellationToken ct);

    Task<bool> TryCompleteLoginAsync(LoginSuccessPersistenceRequest request, CancellationToken ct);
}

public sealed record RefreshTokenLookupResult(
    RefreshToken Token,
    AuthSession Session,
    User User);

public sealed record RefreshRotationRequest(
    Guid TokenId,
    Guid SessionId,
    Guid UserId,
    int ExpectedSecurityVersion,
    Guid NewTokenId,
    string NewTokenHash,
    DateTimeOffset NowUtc,
    DateTimeOffset NewTokenExpiresAtUtc,
    AuthAuditLog AuditLog);

public enum RefreshRotationStatus
{
    Rotated = 1,
    ConcurrentConsumptionOrInvalid = 2,
    UserIneligible = 3
}

public interface IRefreshTokenRepository
{
    Task<RefreshTokenLookupResult?> FindByTokenHashAsync(string tokenHash, CancellationToken ct);

    Task<RefreshRotationStatus> TryRotateRefreshTokenAsync(RefreshRotationRequest request, CancellationToken ct);

    Task RevokeSessionFamilyAsync(
        Guid sessionId,
        DateTimeOffset nowUtc,
        string reason,
        AuthAuditLog auditLog,
        CancellationToken ct);

    Task<bool> IsSessionActiveAsync(
        Guid sessionId,
        Guid userId,
        int tokenSecurityVersion,
        DateTimeOffset nowUtc,
        CancellationToken ct);
}

public interface IAuditLogWriter
{
    Task WriteAsync(AuthAuditLog entry, CancellationToken ct);
}

public interface IPasswordHasherService
{
    string HashPassword(string password);
    bool VerifyPassword(string hashedPassword, string providedPassword);
    void VerifyDummyPassword(string providedPassword);
}

public interface ITokenService
{
    string GenerateAccessToken(User user, Guid sessionId, DateTimeOffset issuedAtUtc, DateTimeOffset expiresAtUtc);
    string GenerateRefreshToken();
    string HashRefreshToken(string rawRefreshToken);
}

public interface IAuthService
{
    Task<LoginResult> LoginAsync(
        LoginCommand command,
        string? correlationId,
        string? clientIp,
        CancellationToken ct);

    Task<RefreshResult> RefreshAsync(
        RefreshCommand command,
        CancellationToken ct);
}
