using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using MyCompany.Application.Abstractions;
using MyCompany.Domain.Constants;
using MyCompany.Domain.Entities;
using MyCompany.Infrastructure.Persistence;

namespace MyCompany.IntegrationTests.TestInfrastructure;

public sealed class ControllableTimeProvider(DateTimeOffset initialUtc) : TimeProvider
{
    private long _ticks = initialUtc.UtcTicks;

    public override DateTimeOffset GetUtcNow() =>
        new(Interlocked.Read(ref _ticks), TimeSpan.Zero);

    public void Advance(TimeSpan delta) =>
        Interlocked.Add(ref _ticks, delta.Ticks);

    public void SetUtcNow(DateTimeOffset utcNow) =>
        Interlocked.Exchange(ref _ticks, utcNow.UtcTicks);
}

public sealed class InMemoryLogSink : ILoggerProvider
{
    public ConcurrentQueue<string> Messages { get; } = new();

    public ILogger CreateLogger(string categoryName) => new SinkLogger(categoryName, Messages);

    public void Dispose() { }

    private sealed class SinkLogger(string category, ConcurrentQueue<string> messages) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            messages.Enqueue($"[{logLevel}] {category}: {formatter(state, exception)}");
        }
    }
}

[ApiController]
[Authorize]
[Route("api/test/protected")]
public sealed class TestProtectedController : ControllerBase
{
    [HttpGet]
    public IActionResult Get() => Ok(new { authenticated = true });
}

public sealed class AuthWebApplicationFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string TestSigningKey = "INTEGRATION-TEST-SIGNING-KEY-AT-LEAST-32-BYTES-2026";
    public const string AllowedOrigin = "https://localhost:5001";

    private readonly string _databaseName = $"MyCompanyAuthTests_{Guid.NewGuid():N}";
    private readonly string _environment;
    private readonly Action<IServiceCollection>? _configureTestServices;
    private readonly Dictionary<string, string?> _extraConfig;

    public ControllableTimeProvider Time { get; } =
        new(new DateTimeOffset(2026, 12, 22, 12, 0, 0, TimeSpan.Zero));

    public InMemoryLogSink LogSink { get; } = new();

    public string ConnectionString =>
        $"Server=(localdb)\\MSSQLLocalDB;Database={_databaseName};Trusted_Connection=True;MultipleActiveResultSets=True;TrustServerCertificate=True";

    public AuthWebApplicationFactory() : this(null, null) { }

    internal AuthWebApplicationFactory(
        Dictionary<string, string?>? extraConfig = null,
        Action<IServiceCollection>? configureTestServices = null,
        string environment = "Development")
    {
        _extraConfig = extraConfig ?? new Dictionary<string, string?>();
        _configureTestServices = configureTestServices;
        _environment = environment;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(_environment);

        builder.ConfigureAppConfiguration((_, config) =>
        {
            var settings = new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = ConnectionString,
                ["Jwt:Issuer"] = "MyCompany.Api",
                ["Jwt:Audience"] = "MyCompany.Client",
                ["Jwt:SigningKey"] = TestSigningKey,
                ["Jwt:AccessTokenLifetimeMinutes"] = "15",
                ["AuthSession:StandardMaxLifetimeHours"] = "8",
                ["AuthSession:RememberMeMaxLifetimeDays"] = "30",
                ["AuthLockout:MaxFailedAttempts"] = "5",
                ["AuthLockout:ObservationWindowMinutes"] = "15",
                ["AuthLockout:LockoutDurationMinutes"] = "15",
                ["AuthRateLimiting:LoginPermitLimit"] = "100",
                ["AuthRateLimiting:LoginWindowSeconds"] = "60",
                ["AuthRateLimiting:RefreshPermitLimit"] = "100",
                ["AuthRateLimiting:RefreshWindowSeconds"] = "60",
                ["Cors:AllowedOrigins:0"] = AllowedOrigin,
                ["Cors:AllowedOrigins:1"] = "https://app.mycompany.test"
            };

            foreach (KeyValuePair<string, string?> kv in _extraConfig)
            {
                settings[kv.Key] = kv.Value;
            }

            config.AddInMemoryCollection(settings);
        });

        builder.ConfigureLogging(logging =>
        {
            logging.AddProvider(LogSink);
        });

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Time);

            services.AddControllers()
                .AddApplicationPart(typeof(TestProtectedController).Assembly);

            _configureTestServices?.Invoke(services);
        });
    }

    public HttpClient CreateHttpsClient()
    {
        return CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri(AllowedOrigin),
            AllowAutoRedirect = false,
            HandleCookies = false
        });
    }

    public async Task<User> SeedUserAsync(
        string username,
        string email,
        string password,
        bool isActive = true,
        bool isDeleted = false,
        int securityVersion = 1,
        DateTimeOffset? lockoutEndUtc = null,
        int failedLoginCount = 0)
    {
        using IServiceScope scope = Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        IPasswordHasherService hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasherService>();
        DateTimeOffset now = Time.GetUtcNow();

        var user = new User
        {
            Id = Guid.NewGuid(),
            Username = username,
            NormalizedUsername = username.Trim().ToUpperInvariant(),
            Email = email,
            NormalizedEmail = email.Trim().ToUpperInvariant(),
            PasswordHash = hasher.HashPassword(password),
            SecurityVersion = securityVersion,
            IsActive = isActive,
            IsDeleted = isDeleted,
            FailedLoginCount = failedLoginCount,
            LockoutEndUtc = lockoutEndUtc,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    }

    public async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        using IServiceScope scope = Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await action(db);
    }

    public async Task WithDbAsync(Func<AppDbContext, Task> action)
    {
        using IServiceScope scope = Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await action(db);
    }

    public async Task InitializeAsync()
    {
        using IServiceScope scope = Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
    }

    public new async Task DisposeAsync()
    {
        try
        {
            await using var conn = new SqlConnection(
                "Server=(localdb)\\MSSQLLocalDB;Database=master;Trusted_Connection=True;TrustServerCertificate=True");
            await conn.OpenAsync();
            await using SqlCommand cmd = conn.CreateCommand();
            cmd.CommandText = $"""
                IF DB_ID(N'{_databaseName}') IS NOT NULL
                BEGIN
                    ALTER DATABASE [{_databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    DROP DATABASE [{_databaseName}];
                END
                """;
            await cmd.ExecuteNonQueryAsync();
        }
        catch
        {
            // Ignore cleanup errors on dispose
        }

        await base.DisposeAsync();
    }
}

public static class HttpTestHelpers
{
    public static HttpRequestMessage CreateLoginRequest(
        object payload,
        string? origin = AuthWebApplicationFactory.AllowedOrigin,
        string? csrfHeader = "1")
    {
        string json = JsonSerializer.Serialize(payload);
        return CreateRawLoginRequest(json, "application/json", origin, csrfHeader);
    }

    public static HttpRequestMessage CreateRawLoginRequest(
        string body,
        string? contentType = "application/json",
        string? origin = AuthWebApplicationFactory.AllowedOrigin,
        string? csrfHeader = "1",
        string? referer = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        {
            Content = contentType is null
                ? new ByteArrayContent(Encoding.UTF8.GetBytes(body))
                : new StringContent(body, Encoding.UTF8, contentType)
        };

        if (origin is not null)
        {
            req.Headers.TryAddWithoutValidation("Origin", origin);
        }

        if (referer is not null)
        {
            req.Headers.TryAddWithoutValidation("Referer", referer);
        }

        if (csrfHeader is not null)
        {
            req.Headers.TryAddWithoutValidation(AuthConstants.Headers.CsrfProtection, csrfHeader);
        }

        return req;
    }

    public static HttpRequestMessage CreateRefreshRequest(
        string? refreshCookieValue,
        string? origin = AuthWebApplicationFactory.AllowedOrigin,
        string? csrfHeader = "1",
        string? referer = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/refresh");

        if (refreshCookieValue is not null)
        {
            req.Headers.Add("Cookie", $"MyCompany.RefreshToken={refreshCookieValue}");
        }

        if (origin is not null)
        {
            req.Headers.TryAddWithoutValidation("Origin", origin);
        }

        if (referer is not null)
        {
            req.Headers.TryAddWithoutValidation("Referer", referer);
        }

        if (csrfHeader is not null)
        {
            req.Headers.TryAddWithoutValidation(AuthConstants.Headers.CsrfProtection, csrfHeader);
        }

        return req;
    }

    public static Dictionary<string, ParsedCookie> ParseSetCookies(HttpResponseMessage response)
    {
        var result = new Dictionary<string, ParsedCookie>(StringComparer.Ordinal);
        if (!response.Headers.TryGetValues("Set-Cookie", out IEnumerable<string>? values))
        {
            return result;
        }

        foreach (string header in values)
        {
            string[] segments = header.Split(';');
            string[] nameValue = segments[0].Split('=', 2);
            string name = nameValue[0].Trim();
            string value = nameValue.Length > 1 ? Uri.UnescapeDataString(nameValue[1].Trim()) : string.Empty;

            bool httpOnly = false;
            bool secure = false;
            string? path = null;
            string? sameSite = null;
            string? expires = null;

            foreach (string rawAttr in segments.Skip(1))
            {
                string attr = rawAttr.Trim();
                if (attr.Equals("httponly", StringComparison.OrdinalIgnoreCase))
                {
                    httpOnly = true;
                }
                else if (attr.Equals("secure", StringComparison.OrdinalIgnoreCase))
                {
                    secure = true;
                }
                else if (attr.StartsWith("path=", StringComparison.OrdinalIgnoreCase))
                {
                    path = attr["path=".Length..];
                }
                else if (attr.StartsWith("samesite=", StringComparison.OrdinalIgnoreCase))
                {
                    sameSite = attr["samesite=".Length..];
                }
                else if (attr.StartsWith("expires=", StringComparison.OrdinalIgnoreCase))
                {
                    expires = attr["expires=".Length..];
                }
            }

            result[name] = new ParsedCookie(name, value, httpOnly, secure, path, sameSite, expires);
        }

        return result;
    }
}

public sealed record ParsedCookie(
    string Name,
    string Value,
    bool HttpOnly,
    bool Secure,
    string? Path,
    string? SameSite,
    string? Expires);
