using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MyCompany.Application.Abstractions;
using MyCompany.Application.DTOs;
using MyCompany.Application.Options;
using MyCompany.Application.Validation;
using MyCompany.Domain.Entities;

namespace MyCompany.Infrastructure.Persistence;

public sealed class DevelopmentUserSeeder(
    AppDbContext dbContext,
    IPasswordHasherService passwordHasher,
    TimeProvider timeProvider,
    IOptions<DevSeedOptions> options,
    ILogger<DevelopmentUserSeeder> logger) : IDevelopmentUserSeeder
{
    #region Public Methods

    public async Task<bool> SeedAsync(CancellationToken cancellationToken = default)
    {
        DevSeedOptions seed = options.Value;
        if (!TryValidateConfiguration(seed, out string username, out string email, out string password))
        {
            return false;
        }

        await EnsureDatabaseReadyAsync(cancellationToken);

        string normalizedUsername = LoginInputValidator.NormalizeIdentifier(username);
        string normalizedEmail = LoginInputValidator.NormalizeIdentifier(email);

        bool exists = await dbContext.Users.AnyAsync(
            u => u.NormalizedUsername == normalizedUsername || u.NormalizedEmail == normalizedEmail,
            cancellationToken);

        if (exists)
        {
            logger.LogInformation("Development seed user {Username} already exists; skipping.", username);
            return false;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        var user = new User
        {
            Id = Guid.CreateVersion7(),
            Username = username,
            NormalizedUsername = normalizedUsername,
            Email = email,
            NormalizedEmail = normalizedEmail,
            PasswordHash = passwordHasher.HashPassword(password),
            SecurityVersion = 1,
            IsActive = true,
            IsDeleted = false,
            FailedLoginCount = 0,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        dbContext.Users.Add(user);
        await dbContext.SaveChangesAsync(cancellationToken);

        logger.LogInformation("Seeded development user {Username} ({UserId}).", user.Username, user.Id);
        return true;
    }

    #endregion

    #region Private Helpers

    private async Task EnsureDatabaseReadyAsync(CancellationToken cancellationToken)
    {
        if (dbContext.Database.GetMigrations().Any())
        {
            await dbContext.Database.MigrateAsync(cancellationToken);
            return;
        }

        await dbContext.Database.EnsureCreatedAsync(cancellationToken);
    }

    private static bool TryValidateConfiguration(
        DevSeedOptions seed,
        out string username,
        out string email,
        out string password)
    {
        bool hasUsername = !string.IsNullOrWhiteSpace(seed.Username);
        bool hasEmail = !string.IsNullOrWhiteSpace(seed.Email);
        bool hasPassword = !string.IsNullOrEmpty(seed.Password);

        if (!hasUsername && !hasEmail && !hasPassword)
        {
            username = string.Empty;
            email = string.Empty;
            password = string.Empty;
            return false;
        }

        if (!hasUsername || !hasEmail || !hasPassword)
        {
            throw new InvalidOperationException(
                "DevSeed configuration is incomplete. Username, Email, and Password must all be provided.");
        }

        ValidatedLoginInput usernameValidation = LoginInputValidator.Validate(
            new LoginCommand(seed.Username, seed.Password, RememberMe: false));

        if (!usernameValidation.IsValid || usernameValidation.IsEmail)
        {
            throw new InvalidOperationException(
                "DevSeed Username or Password failed login validation rules.");
        }

        ValidatedLoginInput emailValidation = LoginInputValidator.Validate(
            new LoginCommand(seed.Email, seed.Password, RememberMe: false));

        if (!emailValidation.IsValid || !emailValidation.IsEmail)
        {
            throw new InvalidOperationException(
                "DevSeed Email failed login validation rules.");
        }

        username = usernameValidation.TrimmedIdentifier;
        email = emailValidation.TrimmedIdentifier;
        password = seed.Password!;
        return true;
    }

    #endregion
}
