using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MyCompany.Application.Abstractions;
using MyCompany.Application.DTOs;
using MyCompany.Application.Options;
using MyCompany.Application.Services;
using MyCompany.Domain.Constants;
using MyCompany.Domain.Entities;
using MyCompany.Infrastructure.Security;

namespace MyCompany.UnitTests;

public sealed class AuthServiceTests
{
    [Fact]
    public async Task LoginAsync_InvalidInput_DoesNotTriggerUserLookup()
    {
        var userRepo = new StubUserAuthRepository();
        var sut = CreateAuthService(userRepo, new StubRefreshTokenRepository(), DateTimeOffset.UtcNow);

        LoginResult result = await sut.LoginAsync(new LoginCommand("ab", "pass", false), "corr-1", "127.0.0.1", CancellationToken.None);

        Assert.True(result.IsValidationError);
        Assert.Equal(0, userRepo.LookupCallCount);
    }

    [Fact]
    public async Task LoginAsync_AmbiguousIdentifier_VerifiesDummyAndReturnsGeneric401()
    {
        var userRepo = new StubUserAuthRepository
        {
            Matches =
            [
                new User { Id = Guid.NewGuid(), Username = "user1", NormalizedUsername = "DUP" },
                new User { Id = Guid.NewGuid(), Username = "user2", NormalizedUsername = "DUP" }
            ]
        };
        var audit = new RecordingAuditWriter();
        var sut = CreateAuthService(userRepo, new StubRefreshTokenRepository(), DateTimeOffset.UtcNow, audit);

        LoginResult result = await sut.LoginAsync(new LoginCommand("dup", "SomePassword1!", false), "corr-2", "127.0.0.1", CancellationToken.None);

        Assert.True(result.IsUnauthorized);
        Assert.Equal(AuthConstants.Messages.InvalidCredentials, result.Message);
        Assert.Single(audit.Entries);
        Assert.Equal(AuthAuditEventType.LoginAmbiguousIdentifier, audit.Entries[0].EventType);
    }

    [Fact]
    public async Task RefreshAsync_RemainingSessionShorterThanJwtLifetime_CapsAccessJwtExpiry()
    {
        DateTimeOffset now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
        DateTimeOffset sessionMax = now.AddMinutes(4); // Less than 15-min JWT lifetime

        var user = new User
        {
            Id = Guid.NewGuid(),
            Username = "alice",
            NormalizedUsername = "ALICE",
            Email = "alice@example.com",
            NormalizedEmail = "ALICE@EXAMPLE.COM",
            SecurityVersion = 1,
            IsActive = true
        };
        var session = new AuthSession
        {
            Id = Guid.NewGuid(),
            UserId = user.Id,
            User = user,
            SecurityVersion = 1,
            RememberMe = false,
            CreatedAtUtc = now.AddHours(-8).AddMinutes(4),
            MaxExpiresAtUtc = sessionMax
        };
        var token = new RefreshToken
        {
            Id = Guid.NewGuid(),
            SessionId = session.Id,
            Session = session,
            TokenHash = "hash",
            CreatedAtUtc = now.AddMinutes(-10),
            ExpiresAtUtc = sessionMax
        };

        var refreshRepo = new StubRefreshTokenRepository
        {
            LookupResult = new RefreshTokenLookupResult(token, session, user),
            RotationStatusToReturn = RefreshRotationStatus.Rotated
        };

        var sut = CreateAuthService(new StubUserAuthRepository(), refreshRepo, now);

        RefreshResult result = await sut.RefreshAsync(new RefreshCommand("raw-token", "corr-3", "127.0.0.1"), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Cookies);
        Assert.Equal(sessionMax, result.Cookies.AccessExpiresAtUtc);
    }

    private static AuthService CreateAuthService(
        StubUserAuthRepository userRepo,
        StubRefreshTokenRepository refreshRepo,
        DateTimeOffset utcNow,
        RecordingAuditWriter? auditWriter = null)
    {
        var jwtOpts = Microsoft.Extensions.Options.Options.Create(new JwtOptions
        {
            Issuer = "MyCompany.Api",
            Audience = "MyCompany.Client",
            SigningKey = "UnitTestSigningKey-AtLeast32BytesLong-2026!",
            AccessTokenLifetimeMinutes = 15
        });
        var sessionOpts = Microsoft.Extensions.Options.Options.Create(new AuthSessionOptions());
        var lockoutOpts = Microsoft.Extensions.Options.Options.Create(new LockoutOptions());

        return new AuthService(
            userRepo,
            refreshRepo,
            auditWriter ?? new RecordingAuditWriter(),
            new PasswordHasherService(),
            new TokenService(jwtOpts),
            new FixedTimeProvider(utcNow),
            jwtOpts,
            sessionOpts,
            lockoutOpts,
            NullLogger<AuthService>.Instance);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class RecordingAuditWriter : IAuditLogWriter
    {
        public List<AuthAuditLog> Entries { get; } = [];
        public Task WriteAsync(AuthAuditLog entry, CancellationToken ct)
        {
            Entries.Add(entry);
            return Task.CompletedTask;
        }
    }

    private sealed class StubUserAuthRepository : IUserAuthRepository
    {
        public int LookupCallCount { get; private set; }
        public IReadOnlyList<User> Matches { get; set; } = [];

        public Task<IReadOnlyList<User>> FindByNormalizedIdentifierAsync(string normalizedIdentifier, CancellationToken ct)
        {
            LookupCallCount++;
            return Task.FromResult(Matches);
        }

        public Task<FailedAttemptOutcome> RecordFailedAttemptAtomicallyAsync(
            Guid userId, DateTimeOffset nowUtc, int maxAttempts, TimeSpan observationWindow, TimeSpan lockoutDuration, CancellationToken ct) =>
            Task.FromResult(new FailedAttemptOutcome(true, false));

        public Task<bool> TryCompleteLoginAsync(LoginSuccessPersistenceRequest request, CancellationToken ct) =>
            Task.FromResult(true);
    }

    private sealed class StubRefreshTokenRepository : IRefreshTokenRepository
    {
        public RefreshTokenLookupResult? LookupResult { get; set; }
        public RefreshRotationStatus RotationStatusToReturn { get; set; } = RefreshRotationStatus.Rotated;

        public Task<RefreshTokenLookupResult?> FindByTokenHashAsync(string tokenHash, CancellationToken ct) =>
            Task.FromResult(LookupResult);

        public Task<RefreshRotationStatus> TryRotateRefreshTokenAsync(RefreshRotationRequest request, CancellationToken ct) =>
            Task.FromResult(RotationStatusToReturn);

        public Task RevokeSessionFamilyAsync(Guid sessionId, DateTimeOffset nowUtc, string reason, AuthAuditLog auditLog, CancellationToken ct) =>
            Task.CompletedTask;

        public Task<bool> IsSessionActiveAsync(Guid sessionId, Guid userId, int tokenSecurityVersion, DateTimeOffset nowUtc, CancellationToken ct) =>
            Task.FromResult(true);
    }
}
