using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MyCompany.Application.Abstractions;
using MyCompany.Application.DTOs;
using MyCompany.Application.Options;
using MyCompany.Application.Security;
using MyCompany.Application.Validation;
using MyCompany.Domain.Constants;
using MyCompany.Domain.Entities;

namespace MyCompany.Application.Services;

/// <summary>
/// Implements AUTH-001 login and refresh session rotation workflows.
/// </summary>
public sealed class AuthService(
    IUserAuthRepository userRepository,
    IRefreshTokenRepository refreshTokenRepository,
    IAuditLogWriter auditLogWriter,
    IPasswordHasherService passwordHasher,
    ITokenService tokenService,
    TimeProvider timeProvider,
    IOptions<JwtOptions> jwtOptions,
    IOptions<AuthSessionOptions> sessionOptions,
    IOptions<LockoutOptions> lockoutOptions,
    ILogger<AuthService> logger) : IAuthService
{
    private readonly JwtOptions _jwtOptions = jwtOptions.Value;
    private readonly AuthSessionOptions _sessionOptions = sessionOptions.Value;
    private readonly LockoutOptions _lockoutOptions = lockoutOptions.Value;

    public async Task<LoginResult> LoginAsync(
        LoginCommand command,
        string? correlationId,
        string? clientIp,
        CancellationToken ct)
    {
        ValidatedLoginInput validated = LoginInputValidator.Validate(command);
        if (!validated.IsValid)
        {
            return LoginResult.ValidationFailed(AuthConstants.Messages.ValidationFailed, validated.Errors);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        string? ipHash = ClientIpHasher.HashIp(clientIp);

        IReadOnlyList<User> matches = await userRepository.FindByNormalizedIdentifierAsync(
            validated.NormalizedIdentifier,
            ct);

        if (matches.Count == 0)
        {
            passwordHasher.VerifyDummyPassword(validated.Password);
            await auditLogWriter.WriteAsync(
                CreateAudit(
                    AuthAuditEventType.LoginFailedInvalidCredentials,
                    now,
                    outcome: "Failure",
                    correlationId: correlationId,
                    clientIpHash: ipHash,
                    detail: "Invalid credentials"),
                ct);

            return LoginResult.Unauthorized(AuthConstants.Messages.InvalidCredentials);
        }

        if (matches.Count > 1)
        {
            passwordHasher.VerifyDummyPassword(validated.Password);
            logger.LogWarning(
                "Ambiguous identifier lookup matched {MatchCount} user records. CorrelationId={CorrelationId}",
                matches.Count,
                correlationId);

            await auditLogWriter.WriteAsync(
                CreateAudit(
                    AuthAuditEventType.LoginAmbiguousIdentifier,
                    now,
                    outcome: "Failure",
                    correlationId: correlationId,
                    clientIpHash: ipHash,
                    detail: "Ambiguous identifier"),
                ct);

            return LoginResult.Unauthorized(AuthConstants.Messages.InvalidCredentials);
        }

        User user = matches[0];

        if (!user.IsEligible(now))
        {
            passwordHasher.VerifyDummyPassword(validated.Password);
            await auditLogWriter.WriteAsync(
                CreateAudit(
                    AuthAuditEventType.LoginFailedIneligible,
                    now,
                    outcome: "Blocked",
                    userId: user.Id,
                    correlationId: correlationId,
                    clientIpHash: ipHash,
                    detail: user.IsLockedOut(now) ? "Account locked" : "Account inactive or deleted"),
                ct);

            return LoginResult.Unauthorized(AuthConstants.Messages.InvalidCredentials);
        }

        if (!passwordHasher.VerifyPassword(user.PasswordHash, validated.Password))
        {
            FailedAttemptOutcome attemptOutcome = await userRepository.RecordFailedAttemptAtomicallyAsync(
                user.Id,
                now,
                _lockoutOptions.MaxFailedAttempts,
                TimeSpan.FromMinutes(_lockoutOptions.ObservationWindowMinutes),
                TimeSpan.FromMinutes(_lockoutOptions.LockoutDurationMinutes),
                ct);

            AuthAuditEventType eventType = attemptOutcome.TransitionedToLockedOut
                ? AuthAuditEventType.LoginLockedOut
                : AuthAuditEventType.LoginFailedInvalidCredentials;

            string detail = attemptOutcome.TransitionedToLockedOut
                ? "Account locked after failed attempts"
                : "Invalid credentials";

            await auditLogWriter.WriteAsync(
                CreateAudit(
                    eventType,
                    now,
                    outcome: "Failure",
                    userId: user.Id,
                    correlationId: correlationId,
                    clientIpHash: ipHash,
                    detail: detail),
                ct);

            return LoginResult.Unauthorized(AuthConstants.Messages.InvalidCredentials);
        }

        TimeSpan maxSessionLifetime = validated.RememberMe
            ? TimeSpan.FromDays(_sessionOptions.RememberMeMaxLifetimeDays)
            : TimeSpan.FromHours(_sessionOptions.StandardMaxLifetimeHours);

        DateTimeOffset sessionMaxExpiresAt = now.Add(maxSessionLifetime);
        DateTimeOffset accessExpiresAt = CapAccessExpiry(now, sessionMaxExpiresAt);

        Guid sessionId = Guid.NewGuid();
        Guid refreshTokenId = Guid.NewGuid();
        string rawRefreshToken = tokenService.GenerateRefreshToken();
        string refreshTokenHash = tokenService.HashRefreshToken(rawRefreshToken);
        string accessToken = tokenService.GenerateAccessToken(user, sessionId, now, accessExpiresAt);

        AuthAuditLog successAudit = CreateAudit(
            AuthAuditEventType.LoginSucceeded,
            now,
            outcome: "Success",
            userId: user.Id,
            sessionId: sessionId,
            correlationId: correlationId,
            clientIpHash: ipHash,
            detail: validated.RememberMe ? "Persistent session established" : "Standard session established");

        bool completed = await userRepository.TryCompleteLoginAsync(
            new LoginSuccessPersistenceRequest(
                UserId: user.Id,
                ExpectedSecurityVersion: user.SecurityVersion,
                SessionId: sessionId,
                RefreshTokenId: refreshTokenId,
                RefreshTokenHash: refreshTokenHash,
                RememberMe: validated.RememberMe,
                NowUtc: now,
                SessionMaxExpiresAtUtc: sessionMaxExpiresAt,
                AuditLog: successAudit),
            ct);

        if (!completed)
        {
            await auditLogWriter.WriteAsync(
                CreateAudit(
                    AuthAuditEventType.LoginFailedIneligible,
                    now,
                    outcome: "Blocked",
                    userId: user.Id,
                    correlationId: correlationId,
                    clientIpHash: ipHash,
                    detail: "Account state changed during login"),
                ct);

            return LoginResult.Unauthorized(AuthConstants.Messages.InvalidCredentials);
        }

        logger.LogInformation(
            "User login succeeded. UserId={UserId}, SessionId={SessionId}, RememberMe={RememberMe}, CorrelationId={CorrelationId}",
            user.Id,
            sessionId,
            validated.RememberMe,
            correlationId);

        return LoginResult.Success(
            AuthConstants.Messages.LoginSucceeded,
            new LoginUserDto(user.Id, user.Username, user.Email),
            new AuthCookiesPayload(
                AccessToken: accessToken,
                AccessExpiresAtUtc: accessExpiresAt,
                RefreshToken: rawRefreshToken,
                RefreshExpiresAtUtc: sessionMaxExpiresAt,
                RememberMe: validated.RememberMe));
    }

    public async Task<RefreshResult> RefreshAsync(RefreshCommand command, CancellationToken ct)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        string? ipHash = ClientIpHasher.HashIp(command.ClientIp);

        if (string.IsNullOrWhiteSpace(command.RawRefreshToken))
        {
            await auditLogWriter.WriteAsync(
                CreateAudit(
                    AuthAuditEventType.RefreshFailedInvalidOrExpired,
                    now,
                    outcome: "Failure",
                    correlationId: command.CorrelationId,
                    clientIpHash: ipHash,
                    detail: "Missing refresh credential"),
                ct);

            return RefreshResult.Unauthorized(AuthConstants.Messages.SessionExpired);
        }

        string tokenHash = tokenService.HashRefreshToken(command.RawRefreshToken);
        RefreshTokenLookupResult? lookup = await refreshTokenRepository.FindByTokenHashAsync(tokenHash, ct);

        if (lookup is null)
        {
            await auditLogWriter.WriteAsync(
                CreateAudit(
                    AuthAuditEventType.RefreshFailedInvalidOrExpired,
                    now,
                    outcome: "Failure",
                    correlationId: command.CorrelationId,
                    clientIpHash: ipHash,
                    detail: "Unknown refresh credential"),
                ct);

            return RefreshResult.Unauthorized(AuthConstants.Messages.SessionExpired);
        }

        RefreshToken token = lookup.Token;
        AuthSession session = lookup.Session;
        User user = lookup.User;

        if (token.IsConsumedOrRevoked)
        {
            await HandleReuseDetectionAsync(session.Id, user.Id, now, command.CorrelationId, ipHash, ct);
            return RefreshResult.Unauthorized(AuthConstants.Messages.SessionExpired);
        }

        if (!session.IsValidAt(now))
        {
            await auditLogWriter.WriteAsync(
                CreateAudit(
                    AuthAuditEventType.RefreshFailedInvalidOrExpired,
                    now,
                    outcome: "Failure",
                    userId: user.Id,
                    sessionId: session.Id,
                    correlationId: command.CorrelationId,
                    clientIpHash: ipHash,
                    detail: session.RevokedAtUtc.HasValue ? "Session revoked" : "Maximum session lifetime expired"),
                ct);

            return RefreshResult.Unauthorized(AuthConstants.Messages.SessionExpired);
        }

        if (token.ExpiresAtUtc <= now)
        {
            await auditLogWriter.WriteAsync(
                CreateAudit(
                    AuthAuditEventType.RefreshFailedInvalidOrExpired,
                    now,
                    outcome: "Failure",
                    userId: user.Id,
                    sessionId: session.Id,
                    correlationId: command.CorrelationId,
                    clientIpHash: ipHash,
                    detail: "Refresh token expired"),
                ct);

            return RefreshResult.Unauthorized(AuthConstants.Messages.SessionExpired);
        }

        if (!user.IsActive || user.IsDeleted || user.SecurityVersion != session.SecurityVersion)
        {
            await refreshTokenRepository.RevokeSessionFamilyAsync(
                session.Id,
                now,
                "AccountIneligibleOrSecurityVersionChanged",
                CreateAudit(
                    AuthAuditEventType.RefreshFailedIneligible,
                    now,
                    outcome: "Blocked",
                    userId: user.Id,
                    sessionId: session.Id,
                    correlationId: command.CorrelationId,
                    clientIpHash: ipHash,
                    detail: "Account disabled, deleted, or credential reset"),
                ct);

            return RefreshResult.Unauthorized(AuthConstants.Messages.SessionExpired);
        }

        if (user.IsLockedOut(now))
        {
            await auditLogWriter.WriteAsync(
                CreateAudit(
                    AuthAuditEventType.RefreshFailedIneligible,
                    now,
                    outcome: "Blocked",
                    userId: user.Id,
                    sessionId: session.Id,
                    correlationId: command.CorrelationId,
                    clientIpHash: ipHash,
                    detail: "Account locked"),
                ct);

            return RefreshResult.Unauthorized(AuthConstants.Messages.SessionExpired);
        }

        DateTimeOffset accessExpiresAt = CapAccessExpiry(now, session.MaxExpiresAtUtc);
        Guid newTokenId = Guid.NewGuid();
        string newRawRefreshToken = tokenService.GenerateRefreshToken();
        string newTokenHash = tokenService.HashRefreshToken(newRawRefreshToken);
        string newAccessToken = tokenService.GenerateAccessToken(user, session.Id, now, accessExpiresAt);

        AuthAuditLog refreshAudit = CreateAudit(
            AuthAuditEventType.SessionRefreshed,
            now,
            outcome: "Success",
            userId: user.Id,
            sessionId: session.Id,
            correlationId: command.CorrelationId,
            clientIpHash: ipHash,
            detail: "Session refreshed and token rotated");

        RefreshRotationStatus status = await refreshTokenRepository.TryRotateRefreshTokenAsync(
            new RefreshRotationRequest(
                TokenId: token.Id,
                SessionId: session.Id,
                UserId: user.Id,
                ExpectedSecurityVersion: session.SecurityVersion,
                NewTokenId: newTokenId,
                NewTokenHash: newTokenHash,
                NowUtc: now,
                NewTokenExpiresAtUtc: session.MaxExpiresAtUtc,
                AuditLog: refreshAudit),
            ct);

        if (status == RefreshRotationStatus.ConcurrentConsumptionOrInvalid)
        {
            await HandleReuseDetectionAsync(session.Id, user.Id, now, command.CorrelationId, ipHash, ct);
            return RefreshResult.Unauthorized(AuthConstants.Messages.SessionExpired);
        }

        if (status == RefreshRotationStatus.UserIneligible)
        {
            await refreshTokenRepository.RevokeSessionFamilyAsync(
                session.Id,
                now,
                "AccountIneligibleOrSecurityVersionChanged",
                CreateAudit(
                    AuthAuditEventType.RefreshFailedIneligible,
                    now,
                    outcome: "Blocked",
                    userId: user.Id,
                    sessionId: session.Id,
                    correlationId: command.CorrelationId,
                    clientIpHash: ipHash,
                    detail: "Account eligibility changed during refresh"),
                ct);

            return RefreshResult.Unauthorized(AuthConstants.Messages.SessionExpired);
        }

        logger.LogInformation(
            "Session refreshed. UserId={UserId}, SessionId={SessionId}, CorrelationId={CorrelationId}",
            user.Id,
            session.Id,
            command.CorrelationId);

        return RefreshResult.Success(
            AuthConstants.Messages.SessionRefreshed,
            new AuthCookiesPayload(
                AccessToken: newAccessToken,
                AccessExpiresAtUtc: accessExpiresAt,
                RefreshToken: newRawRefreshToken,
                RefreshExpiresAtUtc: session.MaxExpiresAtUtc,
                RememberMe: session.RememberMe));
    }

    private async Task HandleReuseDetectionAsync(
        Guid sessionId,
        Guid userId,
        DateTimeOffset now,
        string? correlationId,
        string? ipHash,
        CancellationToken ct)
    {
        logger.LogWarning(
            "Refresh token reuse detected; revoking session family. UserId={UserId}, SessionId={SessionId}, CorrelationId={CorrelationId}",
            userId,
            sessionId,
            correlationId);

        await refreshTokenRepository.RevokeSessionFamilyAsync(
            sessionId,
            now,
            "RefreshTokenReuseDetected",
            CreateAudit(
                AuthAuditEventType.RefreshTokenReuseDetected,
                now,
                outcome: "Blocked",
                userId: userId,
                sessionId: sessionId,
                correlationId: correlationId,
                clientIpHash: ipHash,
                detail: "Refresh token reuse detected; session family revoked"),
            ct);
    }

    private DateTimeOffset CapAccessExpiry(DateTimeOffset now, DateTimeOffset sessionMaxExpiresAt)
    {
        DateTimeOffset candidate = now.AddMinutes(_jwtOptions.AccessTokenLifetimeMinutes);
        return candidate > sessionMaxExpiresAt ? sessionMaxExpiresAt : candidate;
    }

    private static AuthAuditLog CreateAudit(
        AuthAuditEventType eventType,
        DateTimeOffset occurredAtUtc,
        string outcome,
        Guid? userId = null,
        Guid? sessionId = null,
        string? correlationId = null,
        string? clientIpHash = null,
        string? detail = null) =>
        new()
        {
            Id = Guid.NewGuid(),
            EventType = eventType,
            OccurredAtUtc = occurredAtUtc,
            UserId = userId,
            SessionId = sessionId,
            Outcome = outcome,
            CorrelationId = correlationId,
            ClientIpHash = clientIpHash,
            Detail = detail
        };
}
