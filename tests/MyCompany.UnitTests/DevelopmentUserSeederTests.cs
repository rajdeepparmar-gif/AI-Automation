using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MyCompany.Application.Options;
using MyCompany.Infrastructure.Persistence;
using MyCompany.Infrastructure.Security;

namespace MyCompany.UnitTests;

public sealed class DevelopmentUserSeederTests
{
    [Fact]
    public async Task Seed_WhenConfigurationIsEmpty_ReturnsFalse()
    {
        DevelopmentUserSeeder sut = CreateSut(new DevSeedOptions());

        bool seeded = await sut.SeedAsync(CancellationToken.None);

        Assert.False(seeded);
    }

    [Theory]
    [InlineData("dev.operator", null, "DevSeedPass!2026")]
    [InlineData("dev.operator", "", "DevSeedPass!2026")]
    [InlineData(null, "dev.operator@mycompany.test", "DevSeedPass!2026")]
    [InlineData("dev.operator", "dev.operator@mycompany.test", null)]
    [InlineData("dev.operator", "dev.operator@mycompany.test", "")]
    public async Task Seed_WhenConfigurationIsIncomplete_ThrowsInvalidOperationException(
        string? username,
        string? email,
        string? password)
    {
        var options = new DevSeedOptions
        {
            Username = username,
            Email = email,
            Password = password
        };
        DevelopmentUserSeeder sut = CreateSut(options);

        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => sut.SeedAsync(CancellationToken.None));

        if (!string.IsNullOrEmpty(password))
        {
            Assert.DoesNotContain(password, ex.Message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("ab", "dev.operator@mycompany.test")]
    [InlineData("bad$user", "dev.operator@mycompany.test")]
    [InlineData("user@mycompany.test", "dev.operator@mycompany.test")]
    [InlineData("dev.operator", "not-an-email")]
    [InlineData("dev.operator", "bad@@mycompany.test")]
    public async Task Seed_WhenUsernameOrEmailIsInvalid_ThrowsInvalidOperationException(
        string username,
        string email)
    {
        const string secretPassword = "DevSeedPass!2026";
        var options = new DevSeedOptions
        {
            Username = username,
            Email = email,
            Password = secretPassword
        };
        DevelopmentUserSeeder sut = CreateSut(options);

        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => sut.SeedAsync(CancellationToken.None));

        Assert.DoesNotContain(secretPassword, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Seed_WhenPasswordExceedsMaxCodePoints_ThrowsWithoutLeakingPassword()
    {
        string longPassword = new('P', 129);
        var options = new DevSeedOptions
        {
            Username = "dev.operator",
            Email = "dev.operator@mycompany.test",
            Password = longPassword
        };
        DevelopmentUserSeeder sut = CreateSut(options);

        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => sut.SeedAsync(CancellationToken.None));

        Assert.DoesNotContain(longPassword, ex.Message, StringComparison.Ordinal);
    }

    private static DevelopmentUserSeeder CreateSut(DevSeedOptions options)
    {
        DbContextOptions<AppDbContext> dbOptions = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer("Server=(localdb)\\MSSQLLocalDB;Database=UnusedUnitTestDb;Trusted_Connection=True")
            .Options;

        var dbContext = new AppDbContext(dbOptions);
        return new DevelopmentUserSeeder(
            dbContext,
            new PasswordHasherService(),
            TimeProvider.System,
            Options.Create(options),
            NullLogger<DevelopmentUserSeeder>.Instance);
    }
}
