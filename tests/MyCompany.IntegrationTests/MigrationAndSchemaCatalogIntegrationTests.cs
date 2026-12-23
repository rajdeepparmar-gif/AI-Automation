using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MyCompany.Application.Abstractions;
using MyCompany.Domain.Entities;
using MyCompany.IntegrationTests.TestInfrastructure;

namespace MyCompany.IntegrationTests;

public sealed class MigrationAndSchemaCatalogIntegrationTests
{
    private static readonly string[] ExpectedTables =
    [
        "Users",
        "AuthSessions",
        "RefreshTokens",
        "AuthAuditLogs"
    ];

    private static readonly string[] ExpectedUsersColumns =
    [
        "Id",
        "Username",
        "NormalizedUsername",
        "Email",
        "NormalizedEmail",
        "PasswordHash",
        "SecurityVersion",
        "IsActive",
        "IsDeleted",
        "FailedLoginCount",
        "FailedLoginWindowStartUtc",
        "LockoutEndUtc",
        "LastLoginAtUtc",
        "CreatedAtUtc",
        "UpdatedAtUtc",
        "RowVersion"
    ];

    [Fact]
    public async Task Migrations_ApplyToEmptyDatabase_WithNoPendingModelChanges()
    {
        await using var factory = new AuthWebApplicationFactory();
        await factory.InitializeAsync();

        (IReadOnlyList<string> applied, IReadOnlyList<string> pending, bool hasPendingChanges) =
            await factory.WithDbAsync(async db =>
            {
                string[] appliedMigrations = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
                string[] pendingMigrations = (await db.Database.GetPendingMigrationsAsync()).ToArray();
                bool modelPending = db.Database.HasPendingModelChanges();
                return (appliedMigrations, pendingMigrations, modelPending);
            });

        Assert.NotEmpty(applied);
        Assert.Empty(pending);
        Assert.False(hasPendingChanges);
    }

    [Fact]
    public async Task MigratedSchema_UsersTable_ContainsAllExpectedAuthColumns()
    {
        await using var factory = new AuthWebApplicationFactory();
        await factory.InitializeAsync();

        IReadOnlyList<string> actualColumns = await QueryListAsync(
            factory,
            """
            SELECT COLUMN_NAME
            FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_SCHEMA = 'dbo' AND TABLE_NAME = 'Users';
            """,
            reader => reader.GetString(0));

        Assert.All(ExpectedUsersColumns, expected => Assert.Contains(expected, actualColumns));
    }

    [Fact]
    public async Task MigratedSchema_SatisfiesCatalogRules_PrimaryKeysIndexedFksTextLengthsAndNoFloats()
    {
        await using var factory = new AuthWebApplicationFactory();
        await factory.InitializeAsync();

        IReadOnlyList<string> tablesWithoutPrimaryKey = await QueryListAsync(
            factory,
            """
            SELECT t.name
            FROM sys.tables t
            WHERE t.schema_id = SCHEMA_ID('dbo')
              AND t.name <> '__EFMigrationsHistory'
              AND NOT EXISTS (
                  SELECT 1
                  FROM sys.key_constraints kc
                  WHERE kc.parent_object_id = t.object_id AND kc.type = 'PK'
              );
            """,
            reader => reader.GetString(0));

        IReadOnlyList<string> unindexedForeignKeys = await QueryListAsync(
            factory,
            """
            SELECT OBJECT_NAME(fk.parent_object_id) + '.' + c.name
            FROM sys.foreign_keys fk
            INNER JOIN sys.foreign_key_columns fkc ON fk.object_id = fkc.constraint_object_id
            INNER JOIN sys.columns c ON c.object_id = fkc.parent_object_id AND c.column_id = fkc.parent_column_id
            WHERE NOT EXISTS (
                SELECT 1
                FROM sys.index_columns ic
                INNER JOIN sys.indexes i ON i.object_id = ic.object_id AND i.index_id = ic.index_id
                WHERE ic.object_id = fkc.parent_object_id
                  AND ic.column_id = fkc.parent_column_id
                  AND ic.key_ordinal = 1
                  AND i.is_hypothetical = 0
            );
            """,
            reader => reader.GetString(0));

        IReadOnlyList<string> unboundedTextColumns = await QueryListAsync(
            factory,
            """
            SELECT TABLE_NAME + '.' + COLUMN_NAME
            FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_SCHEMA = 'dbo'
              AND TABLE_NAME <> '__EFMigrationsHistory'
              AND DATA_TYPE IN ('nvarchar', 'varchar', 'nchar', 'char')
              AND (CHARACTER_MAXIMUM_LENGTH IS NULL OR CHARACTER_MAXIMUM_LENGTH <= 0);
            """,
            reader => reader.GetString(0));

        IReadOnlyList<string> floatingPointColumns = await QueryListAsync(
            factory,
            """
            SELECT TABLE_NAME + '.' + COLUMN_NAME
            FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_SCHEMA = 'dbo'
              AND TABLE_NAME <> '__EFMigrationsHistory'
              AND DATA_TYPE IN ('float', 'real');
            """,
            reader => reader.GetString(0));

        IReadOnlyList<string> existingTables = await QueryListAsync(
            factory,
            """
            SELECT TABLE_NAME
            FROM INFORMATION_SCHEMA.TABLES
            WHERE TABLE_SCHEMA = 'dbo' AND TABLE_TYPE = 'BASE TABLE';
            """,
            reader => reader.GetString(0));

        Assert.All(ExpectedTables, table => Assert.Contains(table, existingTables));
        Assert.Empty(tablesWithoutPrimaryKey);
        Assert.Empty(unindexedForeignKeys);
        Assert.Empty(unboundedTextColumns);
        Assert.Empty(floatingPointColumns);
    }

    [Fact]
    public async Task MigratedDatabase_WhenQueryingNonExistentUser_ReturnsEmptyWithoutSqlErrors()
    {
        await using var factory = new AuthWebApplicationFactory();
        await factory.InitializeAsync();

        using IServiceScope scope = factory.Services.CreateScope();
        IUserAuthRepository repository = scope.ServiceProvider.GetRequiredService<IUserAuthRepository>();

        IReadOnlyList<User> matches = await repository.FindByNormalizedIdentifierAsync("NONEXISTENT_USER", CancellationToken.None);

        Assert.Empty(matches);
    }

    private static async Task<IReadOnlyList<T>> QueryListAsync<T>(
        AuthWebApplicationFactory factory,
        string sql,
        Func<DbDataReader, T> map)
    {
        return await factory.WithDbAsync(async db =>
        {
            DbConnection connection = db.Database.GetDbConnection();
            if (connection.State != System.Data.ConnectionState.Open)
            {
                await db.Database.OpenConnectionAsync();
            }

            await using DbCommand command = connection.CreateCommand();
            command.CommandText = sql;
            await using DbDataReader reader = await command.ExecuteReaderAsync();

            List<T> results = [];
            while (await reader.ReadAsync())
            {
                results.Add(map(reader));
            }

            return (IReadOnlyList<T>)results;
        });
    }
}
