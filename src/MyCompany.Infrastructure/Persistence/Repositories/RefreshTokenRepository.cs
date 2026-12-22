using System.Data;
using Dapper;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using MyCompany.Application.Abstractions;
using MyCompany.Domain.Entities;

namespace MyCompany.Infrastructure.Persistence.Repositories;

public sealed class RefreshTokenRepository(AppDbContext dbContext) : IRefreshTokenRepository
{
    public async Task<RefreshTokenLookupResult?> FindByTokenHashAsync(string tokenHash, CancellationToken ct)
    {
        RefreshToken? token = await dbContext.RefreshTokens
            .AsNoTracking()
            .Include(t => t.Session!)
            .ThenInclude(s => s.User!)
            .FirstOrDefaultAsync(t => t.TokenHash == tokenHash, ct);

        if (token?.Session?.User is null)
        {
            return null;
        }

        return new RefreshTokenLookupResult(token, token.Session, token.Session.User);
    }

    public async Task<RefreshRotationStatus> TryRotateRefreshTokenAsync(
        RefreshRotationRequest request,
        CancellationToken ct)
    {
        const string consumeSql = """
            UPDATE rt
            SET rt.ConsumedAtUtc = @NowUtc,
                rt.ReplacedByTokenId = @NewTokenId
            FROM RefreshTokens rt
            INNER JOIN AuthSessions s ON s.Id = rt.SessionId
            INNER JOIN Users u ON u.Id = s.UserId
            WHERE rt.Id = @TokenId
              AND rt.ConsumedAtUtc IS NULL
              AND rt.RevokedAtUtc IS NULL
              AND rt.ExpiresAtUtc > @NowUtc
              AND s.RevokedAtUtc IS NULL
              AND s.MaxExpiresAtUtc > @NowUtc
              AND u.IsActive = 1
              AND u.IsDeleted = 0
              AND u.SecurityVersion = @ExpectedSecurityVersion
              AND (u.LockoutEndUtc IS NULL OR u.LockoutEndUtc <= @NowUtc);
            """;

        await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(ct);
        IDbConnection connection = dbContext.Database.GetDbConnection();

        int affected = await connection.ExecuteAsync(
            new CommandDefinition(
                consumeSql,
                new
                {
                    request.TokenId,
                    request.NewTokenId,
                    request.NowUtc,
                    request.ExpectedSecurityVersion
                },
                transaction: transaction.GetDbTransaction(),
                cancellationToken: ct));

        if (affected != 1)
        {
            await transaction.RollbackAsync(ct);

            var userState = await dbContext.Users
                .AsNoTracking()
                .Where(u => u.Id == request.UserId)
                .Select(u => new { u.IsActive, u.IsDeleted, u.SecurityVersion, u.LockoutEndUtc })
                .FirstOrDefaultAsync(ct);

            if (userState is null ||
                !userState.IsActive ||
                userState.IsDeleted ||
                userState.SecurityVersion != request.ExpectedSecurityVersion ||
                (userState.LockoutEndUtc.HasValue && userState.LockoutEndUtc.Value > request.NowUtc))
            {
                return RefreshRotationStatus.UserIneligible;
            }

            return RefreshRotationStatus.ConcurrentConsumptionOrInvalid;
        }

        const string updateSessionSql = """
            UPDATE AuthSessions
            SET LastRefreshedAtUtc = @NowUtc
            WHERE Id = @SessionId;
            """;

        await connection.ExecuteAsync(
            new CommandDefinition(
                updateSessionSql,
                new { request.SessionId, request.NowUtc },
                transaction: transaction.GetDbTransaction(),
                cancellationToken: ct));

        var replacementToken = new RefreshToken
        {
            Id = request.NewTokenId,
            SessionId = request.SessionId,
            TokenHash = request.NewTokenHash,
            CreatedAtUtc = request.NowUtc,
            ExpiresAtUtc = request.NewTokenExpiresAtUtc
        };

        dbContext.RefreshTokens.Add(replacementToken);
        dbContext.AuthAuditLogs.Add(request.AuditLog);

        await dbContext.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return RefreshRotationStatus.Rotated;
    }

    public async Task RevokeSessionFamilyAsync(
        Guid sessionId,
        DateTimeOffset nowUtc,
        string reason,
        AuthAuditLog auditLog,
        CancellationToken ct)
    {
        const string revokeSessionSql = """
            UPDATE AuthSessions
            SET RevokedAtUtc = COALESCE(RevokedAtUtc, @NowUtc),
                RevocationReason = COALESCE(RevocationReason, @Reason)
            WHERE Id = @SessionId;

            UPDATE RefreshTokens
            SET RevokedAtUtc = COALESCE(RevokedAtUtc, @NowUtc)
            WHERE SessionId = @SessionId
              AND RevokedAtUtc IS NULL;
            """;

        await using IDbContextTransaction transaction = await dbContext.Database.BeginTransactionAsync(ct);
        IDbConnection connection = dbContext.Database.GetDbConnection();

        await connection.ExecuteAsync(
            new CommandDefinition(
                revokeSessionSql,
                new { SessionId = sessionId, NowUtc = nowUtc, Reason = reason },
                transaction: transaction.GetDbTransaction(),
                cancellationToken: ct));

        dbContext.AuthAuditLogs.Add(auditLog);
        await dbContext.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<bool> IsSessionActiveAsync(
        Guid sessionId,
        Guid userId,
        int tokenSecurityVersion,
        DateTimeOffset nowUtc,
        CancellationToken ct)
    {
        const string sql = """
            SELECT CAST(
                CASE WHEN EXISTS (
                    SELECT 1
                    FROM AuthSessions s
                    INNER JOIN Users u ON u.Id = s.UserId
                    WHERE s.Id = @SessionId
                      AND s.UserId = @UserId
                      AND s.RevokedAtUtc IS NULL
                      AND s.MaxExpiresAtUtc > @NowUtc
                      AND s.SecurityVersion = @TokenSecurityVersion
                      AND u.IsActive = 1
                      AND u.IsDeleted = 0
                      AND u.SecurityVersion = @TokenSecurityVersion
                ) THEN 1 ELSE 0 END AS BIT);
            """;

        IDbConnection connection = dbContext.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await dbContext.Database.OpenConnectionAsync(ct);
        }

        return await connection.QuerySingleAsync<bool>(
            new CommandDefinition(
                sql,
                new
                {
                    SessionId = sessionId,
                    UserId = userId,
                    TokenSecurityVersion = tokenSecurityVersion,
                    NowUtc = nowUtc
                },
                cancellationToken: ct));
    }
}
