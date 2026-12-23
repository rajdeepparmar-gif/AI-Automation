using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MyCompany.Application.Abstractions;
using MyCompany.Domain.Constants;
using MyCompany.Domain.Entities;
using MyCompany.Infrastructure.Persistence;
using MyCompany.IntegrationTests.TestInfrastructure;

namespace MyCompany.IntegrationTests;

public sealed class DevelopmentUserSeederIntegrationTests
{
    [Fact]
    public async Task DevelopmentHost_SeedsConfiguredUserIdempotently_AndSupportsLoginFlow()
    {
        const string username = "dev.operator";
        const string email = "dev.operator@mycompany.test";
        const string password = "DevSeedPass!2026";

        var extraConfig = new Dictionary<string, string?>
        {
            ["DevSeed:Username"] = username,
            ["DevSeed:Email"] = email,
            ["DevSeed:Password"] = password
        };

        await using var factory = new AuthWebApplicationFactory(extraConfig);
        await factory.InitializeAsync();

        User? seededUser = await factory.WithDbAsync(db =>
            db.Users.SingleOrDefaultAsync(u => u.NormalizedUsername == "DEV.OPERATOR"));

        Assert.NotNull(seededUser);
        Assert.Equal(username, seededUser.Username);
        Assert.Equal(email, seededUser.Email);
        Assert.Equal("DEV.OPERATOR@MYCOMPANY.TEST", seededUser.NormalizedEmail);
        Assert.StartsWith("v1$310000$", seededUser.PasswordHash, StringComparison.Ordinal);
        Assert.True(seededUser.IsActive);
        Assert.False(seededUser.IsDeleted);
        Assert.Equal(1, seededUser.SecurityVersion);
        Assert.Equal(0, seededUser.FailedLoginCount);
        Assert.Equal(7, seededUser.Id.Version);

        using (IServiceScope scope = factory.Services.CreateScope())
        {
            IDevelopmentUserSeeder seeder = scope.ServiceProvider.GetRequiredService<IDevelopmentUserSeeder>();
            bool secondRunInserted = await seeder.SeedAsync(CancellationToken.None);
            Assert.False(secondRunInserted);
        }

        int userCount = await factory.WithDbAsync(db =>
            db.Users.CountAsync(u => u.NormalizedUsername == "DEV.OPERATOR"));
        Assert.Equal(1, userCount);

        using HttpClient client = factory.CreateHttpsClient();

        using HttpResponseMessage usernameLogin = await client.SendAsync(
            HttpTestHelpers.CreateLoginRequest(new { identifier = username, password }));
        Assert.Equal(HttpStatusCode.OK, usernameLogin.StatusCode);

        using HttpResponseMessage emailLogin = await client.SendAsync(
            HttpTestHelpers.CreateLoginRequest(new { identifier = email, password }));
        Assert.Equal(HttpStatusCode.OK, emailLogin.StatusCode);

        using HttpResponseMessage wrongPasswordLogin = await client.SendAsync(
            HttpTestHelpers.CreateLoginRequest(new { identifier = username, password = "WrongPassword!99" }));
        Assert.Equal(HttpStatusCode.Unauthorized, wrongPasswordLogin.StatusCode);
        string errorBody = await wrongPasswordLogin.Content.ReadAsStringAsync();
        Assert.Contains(AuthConstants.Messages.InvalidCredentials, errorBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Seed_WhenEmailAlreadyExistsWithDifferentUsername_ReturnsFalseWithoutInserting()
    {
        await using var factory = new AuthWebApplicationFactory();
        await factory.InitializeAsync();
        await factory.SeedUserAsync("existing.user", "shared.dev@mycompany.test", "ExistingPass!2026");

        using IServiceScope scope = factory.Services.CreateScope();
        var options = Microsoft.Extensions.Options.Options.Create(new MyCompany.Application.Options.DevSeedOptions
        {
            Username = "different.user",
            Email = "SHARED.DEV@MYCOMPANY.TEST",
            Password = "DevSeedPass!2026"
        });
        var seeder = new DevelopmentUserSeeder(
            scope.ServiceProvider.GetRequiredService<AppDbContext>(),
            scope.ServiceProvider.GetRequiredService<IPasswordHasherService>(),
            factory.Time,
            options,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<DevelopmentUserSeeder>.Instance);

        bool inserted = await seeder.SeedAsync(CancellationToken.None);

        Assert.False(inserted);
        int count = await factory.WithDbAsync(db => db.Users.CountAsync());
        Assert.Equal(1, count);
    }

    [Fact]
    public async Task ProductionHost_DoesNotSeedUser_EvenWhenDevSeedConfigurationIsPresent()
    {
        string dbName = $"MyCompanyProdSeedTest_{Guid.NewGuid():N}";
        string connectionString =
            $"Server=(localdb)\\MSSQLLocalDB;Database={dbName};Trusted_Connection=True;MultipleActiveResultSets=True;TrustServerCertificate=True";

        try
        {
            await using var prodFactory = new ProductionSeedTestFactory(connectionString);
            using (IServiceScope scope = prodFactory.Services.CreateScope())
            {
                AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                await db.Database.EnsureCreatedAsync();

                int count = await db.Users.CountAsync();
                Assert.Equal(0, count);
            }
        }
        finally
        {
            await using var conn = new SqlConnection(
                "Server=(localdb)\\MSSQLLocalDB;Database=master;Trusted_Connection=True;TrustServerCertificate=True");
            await conn.OpenAsync();
            await using SqlCommand cmd = conn.CreateCommand();
            cmd.CommandText = $"""
                IF DB_ID(N'{dbName}') IS NOT NULL
                BEGIN
                    ALTER DATABASE [{dbName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    DROP DATABASE [{dbName}];
                END
                """;
            await cmd.ExecuteNonQueryAsync();
        }
    }

    private sealed class ProductionSeedTestFactory(string connectionString) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Production");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = connectionString,
                    ["Jwt:SigningKey"] = AuthWebApplicationFactory.TestSigningKey,
                    ["DevSeed:Username"] = "prod.should.not.seed",
                    ["DevSeed:Email"] = "prod.should.not.seed@mycompany.test",
                    ["DevSeed:Password"] = "ProdBlocked!2026"
                });
            });
        }
    }
}
