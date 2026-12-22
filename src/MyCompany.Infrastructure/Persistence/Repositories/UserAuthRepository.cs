using System.Data;
using Dapper;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using MyCompany.Application.Abstractions;
using MyCompany.Domain.Entities;

namespace MyCompany.Infrastructure.Persistence.Repositories;

public sealed class UserAuthRepository(AppDbContext dbContext) : IUserAuthRepository
{
    public async Task<IReadOnlyList<User>> FindByNormalizedIdentifierAsync(
        string normalizedIdentifier,
        CancellationToken ct)
    {
        return await dbContext.Users
            .AsNoTracking()
            .Where(u => u.NormalizedUsername == normalizedIdentifier || u.NormalizedEmail == normalizedIdentifier)
            .Take(2)
            .ToListAsync(ct);
    }

    public async Task<FailedAttemptOutcome> RecordFailedAttemptAtomicallyAsync(
        Guid userId,
        DateTimeOffset nowUtc,
        int maxAttempts,
        TimeSpan observationWindow,
        TimeSpan lockoutDuration,
        CancellationToken ct)
    {
        const string sql = """
            UPDATE Users
            SET
                FailedLoginWindowStartUtc = CASE
                    WHEN LockoutEndUtc IS NOT NULL AND LockoutEndUtc <= @NowUtc THEN @NowUtc
                    WHEN FailedLoginWindowStartUtc IS NULL OR DATEADD(SECOND, @WindowSeconds, FailedLoginWindowStartUtc) <= @NowUtc THEN @NowUtc
                    ELSE FailedLoginWindowStartUtc
                END,
                FailedLoginCount = CASE
                    WHEN LockoutEndUtc IS NOT NULL AND LockoutEndUtc <= @NowUtc THEN 1
                    WHEN FailedLoginWindowStartUtc IS NULL OR DATEADD(SECOND, @WindowSeconds, FailedLoginWindowStartUtc) <= @NowUtc THEN 1
                    ELSE FailedLoginCount + 1
                END,
                LockoutEndUtc = CASE
                    WHEN LockoutEndUtc IS NOT NULL AND LockoutEndUtc <= @NowUtc THEN
                        CASE WHEN 1 >= @MaxAttempts THEN DATEADD(SECOND, @LockoutSeconds, @NowUtc) ELSE NULL END
                    WHEN FailedLoginWindowStartUtc IS NULL OR DATEADD(SECOND, @WindowSeconds, FailedLoginWindowStartUtc) <= @NowUtc THEN
                        CASE WHEN 1 >= @MaxAttempts THEN DATEADD(SECOND, @LockoutSeconds, @NowUtc) ELSE NULL END
                    WHEN FailedLoginCount + 1 >= @MaxAttempts THEN DATEADD(SECOND, @LockoutSeconds, @NowUtc)
                    ELSE NULL
                END,
                UpdatedAtUtc = @NowUtc
            OUTPUT INSERTED.LockoutEndUtc
            WHERE Id = @UserId
              AND IsActive = 1
              AND IsDeleted = 0
              AND (LockoutEndUtc IS NULL OR LockoutEndUtc <= @NowUtc);
            """;

        IDbConnection connection = dbContext.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await dbContext.Database.OpenConnectionAsync(ct);
        }

        DateTimeOffset? insertedLockoutEnd = await connection.QuerySingleOrDefaultAsync<DateTimeOffset?>(
            new CommandDefinition(
                sql,
                new
                {
                    UserId = userId,
                    NowUtc = nowUtc,
                    WindowSeconds = (int)Math.Ceiling(observationWindow.TotalSeconds),
                    MaxAttempts = maxAttempts,
                    LockoutSeconds = (int)Math.Ceiling(lockoutDuration.TotalSeconds)
                },
                cancellationToken: ct));

        // If 0 rows matched, QuerySingleOrDefaultAsync returns default(DateTimeOffset?) = null.
        // We only care whether this failure transitioned the user into lockout.
        bool transitionedToLockedOut = insertedLockoutEnd.HasValue && insertedLockoutEnd.Value > nowUtc;
        return new FailedAttemptOutcome(WasUpdated: true, TransitionedToLockedOut: transitionedToLockedOut);
    }

    public async Task<bool> TryCompleteLoginAsync(
        LoginSuccessPersistenceRequest request,
        CancellationToken ct)
    {
        const string resetUserSql = """
            UPDATE Users
            SET
                FailedLoginCount = 0,
                FailedLoginWindowStartUtc = NULL,
                LockoutEndUtc = NULL,
                LastLoginAtUtc = @NowUtc,
                UpdatedAtUtc = @NowUtc
            WHERE Id = @UserId
              AND IsActive = 1
              AND IsDeleted = 0
              AND SecurityVersion = @ExpectedSecurityVersion
              AND (LockoutEndUtc IS NULL OR LockoutEndUtc <= @NowUtc);
            """;

        await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(ct);
        IDbConnection connection = dbContext.Database.GetDbConnection();

        int affected = await connection.ExecuteAsync(
            new CommandDefinition(
                resetUserSql,
                new
                {
                    request.UserId,
                    request.ExpectedSecurityVersion,
                    request.NowUtc
                },
                transaction: transaction.GetDbTransaction(),
                cancellationToken: ct));

        if (affected != 1)
        {
            await transaction.RollbackAsync(ct);
            return false;
        }

        var session = new AuthSession
        {
            Id = request.SessionId,
            UserId = request.UserId,
            SecurityVersion = request.ExpectedSecurityVersion,
            RememberMe = request.RememberMe,
            CreatedAtUtc = request.NowUtc,
            MaxExpiresAtUtc = request.SessionMaxExpiresAtUtc
        };

        var refreshToken = new RefreshToken
        {
            Id = request.RefreshTokenId,
            SessionId = request.SessionId,
            TokenHash = request.RefreshTokenHash,
            CreatedAtUtc = request.NowUtc,
            ExpiresAtUtc = request.SessionMaxExpiresAtUtc
        };

        dbContext.AuthSessions.Add(session);
        dbContext.RefreshTokens.Add(refreshToken);
        dbContext.AuthAuditLogs.Add(request.AuditLog);

        await dbContext.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }
}
