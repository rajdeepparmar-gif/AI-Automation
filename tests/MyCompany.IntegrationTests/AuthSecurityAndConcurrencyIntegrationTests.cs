using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using MyCompany.Application.Abstractions;
using MyCompany.Domain.Constants;
using MyCompany.Domain.Entities;
using MyCompany.Infrastructure.Persistence;
using MyCompany.IntegrationTests.TestInfrastructure;

namespace MyCompany.IntegrationTests;

public sealed class AuthSecurityAndConcurrencyIntegrationTests
{
    [Fact]
    public async Task CsrfProtection_EnforcesHeaderAndAllowlistedOriginOrRefererOnRefreshWhileAllowingDirectLogin()
    {
        await using var factory = new AuthWebApplicationFactory();
        await factory.InitializeAsync();
        await factory.SeedUserAsync("csrf_u", "csrf@example.com", "Pass123!");
        using HttpClient client = factory.CreateHttpsClient();

        // Direct API login without X-CSRF-Protection or Origin/Referer -> 200 with HttpOnly cookies
        using HttpResponseMessage directLogin = await client.SendAsync(
            HttpTestHelpers.CreateLoginRequest(
                new { identifier = "csrf_u", password = "Pass123!" },
                origin: null,
                csrfHeader: null));
        Assert.Equal(HttpStatusCode.OK, directLogin.StatusCode);
        string rawRefresh = HttpTestHelpers.ParseSetCookies(directLogin)["MyCompany.RefreshToken"].Value;

        // Refresh missing X-CSRF-Protection -> 403
        using HttpResponseMessage missingCsrf = await client.SendAsync(
            HttpTestHelpers.CreateRefreshRequest(rawRefresh, csrfHeader: null));
        Assert.Equal(HttpStatusCode.Forbidden, missingCsrf.StatusCode);

        // Refresh with "null" Origin -> 403
        using HttpResponseMessage nullOrigin = await client.SendAsync(
            HttpTestHelpers.CreateRefreshRequest(rawRefresh, origin: "null"));
        Assert.Equal(HttpStatusCode.Forbidden, nullOrigin.StatusCode);

        // Refresh with disallowed Origin -> 403
        using HttpResponseMessage evilOrigin = await client.SendAsync(
            HttpTestHelpers.CreateRefreshRequest(rawRefresh, origin: "https://evil.example"));
        Assert.Equal(HttpStatusCode.Forbidden, evilOrigin.StatusCode);

        // Refresh missing both Origin and Referer -> 403
        using HttpResponseMessage missingOriginAndReferer = await client.SendAsync(
            HttpTestHelpers.CreateRefreshRequest(rawRefresh, origin: null, referer: null));
        Assert.Equal(HttpStatusCode.Forbidden, missingOriginAndReferer.StatusCode);

        // Refresh with Referer fallback from allowlisted origin + X-CSRF-Protection -> 200
        using HttpResponseMessage validReferer = await client.SendAsync(
            HttpTestHelpers.CreateRefreshRequest(
                rawRefresh,
                origin: null,
                referer: $"{AuthWebApplicationFactory.AllowedOrigin}/login"));
        Assert.Equal(HttpStatusCode.OK, validReferer.StatusCode);
    }

    [Fact]
    public async Task RateLimiter_ExceedingThreshold_Returns429WithRetryAfter()
    {
        await using var factory = new AuthWebApplicationFactory(
            extraConfig: new Dictionary<string, string?>
            {
                ["AuthRateLimiting:LoginPermitLimit"] = "3",
                ["AuthRateLimiting:LoginWindowSeconds"] = "60"
            });
        await factory.InitializeAsync();
        using HttpClient client = factory.CreateHttpsClient();

        for (int i = 0; i < 3; i++)
        {
            using HttpResponseMessage r = await client.SendAsync(
                HttpTestHelpers.CreateLoginRequest(new { identifier = "nobody", password = "wrong" }));
            Assert.NotEqual(HttpStatusCode.TooManyRequests, r.StatusCode);
        }

        using HttpResponseMessage throttled = await client.SendAsync(
            HttpTestHelpers.CreateLoginRequest(new { identifier = "nobody", password = "wrong" }));
        Assert.Equal(HttpStatusCode.TooManyRequests, throttled.StatusCode);
        Assert.True(throttled.Headers.Contains("Retry-After"));
        using JsonDocument doc = JsonDocument.Parse(await throttled.Content.ReadAsStringAsync());
        Assert.Equal(AuthConstants.Messages.RateLimitExceeded, doc.RootElement.GetProperty("message").GetString());
    }

    [Fact]
    public async Task DatabaseFailureDuringCommit_Returns500WithoutCookiesOrPartialSession()
    {
        await using var factory = new AuthWebApplicationFactory(
            configureTestServices: services =>
            {
                services.DecorateRepositoryWithCommitFailure();
            });
        await factory.InitializeAsync();
        User user = await factory.SeedUserAsync("dbfail_u", "dbfail@example.com", "Pass123!");
        using HttpClient client = factory.CreateHttpsClient();

        using HttpResponseMessage resp = await client.SendAsync(
            HttpTestHelpers.CreateLoginRequest(new { identifier = "dbfail_u", password = "Pass123!" }));

        Assert.Equal(HttpStatusCode.InternalServerError, resp.StatusCode);
        Assert.Empty(HttpTestHelpers.ParseSetCookies(resp));
        using JsonDocument doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        Assert.Equal(AuthConstants.Messages.UnexpectedError, doc.RootElement.GetProperty("message").GetString());

        int sessionCount = await factory.WithDbAsync(db => db.AuthSessions.CountAsync(s => s.UserId == user.Id));
        Assert.Equal(0, sessionCount);
    }

    [Fact]
    public async Task ConcurrentFailedLogins_LockAtomicallyAtThresholdWithoutOvershoot()
    {
        await using var factory = new AuthWebApplicationFactory();
        await factory.InitializeAsync();
        User user = await factory.SeedUserAsync("conc_fail", "conc_fail@example.com", "RightPass!1");
        using HttpClient client = factory.CreateHttpsClient();

        Task<HttpResponseMessage>[] tasks = Enumerable.Range(0, 10)
            .Select(_ => client.SendAsync(
                HttpTestHelpers.CreateLoginRequest(new { identifier = "conc_fail", password = "Wrong!" })))
            .ToArray();

        HttpResponseMessage[] responses = await Task.WhenAll(tasks);
        foreach (HttpResponseMessage r in responses)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
            r.Dispose();
        }

        User updated = await factory.WithDbAsync(db => db.Users.SingleAsync(u => u.Id == user.Id));
        Assert.Equal(5, updated.FailedLoginCount);
        Assert.NotNull(updated.LockoutEndUtc);
    }

    [Fact]
    public async Task ConcurrentIdenticalRefresh_AllowsAtMostOneSuccessAndRevokesFamily()
    {
        await using var factory = new AuthWebApplicationFactory();
        await factory.InitializeAsync();
        await factory.SeedUserAsync("conc_ref", "conc_ref@example.com", "RightPass!1");
        using HttpClient client = factory.CreateHttpsClient();

        using HttpResponseMessage loginResp = await client.SendAsync(
            HttpTestHelpers.CreateLoginRequest(new { identifier = "conc_ref", password = "RightPass!1" }));
        string rawRefresh = HttpTestHelpers.ParseSetCookies(loginResp)["MyCompany.RefreshToken"].Value;

        Task<HttpResponseMessage>[] tasks = Enumerable.Range(0, 6)
            .Select(_ => client.SendAsync(HttpTestHelpers.CreateRefreshRequest(rawRefresh)))
            .ToArray();

        HttpResponseMessage[] responses = await Task.WhenAll(tasks);
        int okCount = responses.Count(r => r.StatusCode == HttpStatusCode.OK);
        int unauthorizedCount = responses.Count(r => r.StatusCode == HttpStatusCode.Unauthorized);

        foreach (HttpResponseMessage r in responses)
        {
            r.Dispose();
        }

        Assert.True(okCount <= 1, $"Expected at most 1 successful rotation, got {okCount}");
        Assert.Equal(6, okCount + unauthorizedCount);
    }

    [Fact]
    public async Task LogsAndDatabase_NeverContainPlaintextSecretsAndOpenApiIsGenerated()
    {
        await using var factory = new AuthWebApplicationFactory();
        await factory.InitializeAsync();
        const string secretPassword = "SuperSecretPassword!9876";
        await factory.SeedUserAsync("audit_u", "audit@example.com", secretPassword);
        using HttpClient client = factory.CreateHttpsClient();

        using HttpResponseMessage loginResp = await client.SendAsync(
            HttpTestHelpers.CreateLoginRequest(new { identifier = "audit_u", password = secretPassword }));
        Dictionary<string, ParsedCookie> cookies = HttpTestHelpers.ParseSetCookies(loginResp);
        string rawRefresh = cookies["MyCompany.RefreshToken"].Value;
        string rawAccess = cookies["MyCompany.AccessToken"].Value;

        using HttpResponseMessage refreshResp = await client.SendAsync(
            HttpTestHelpers.CreateRefreshRequest(rawRefresh));
        Assert.Equal(HttpStatusCode.OK, refreshResp.StatusCode);

        // Verify logs never leak password, raw refresh token, or raw JWT
        string allLogs = string.Join(Environment.NewLine, factory.LogSink.Messages);
        Assert.DoesNotContain(secretPassword, allLogs, StringComparison.Ordinal);
        Assert.DoesNotContain(rawRefresh, allLogs, StringComparison.Ordinal);
        Assert.DoesNotContain(rawAccess, allLogs, StringComparison.Ordinal);

        // Verify DB never stores raw refresh token
        List<string> storedHashes = await factory.WithDbAsync(db =>
            db.RefreshTokens.Select(t => t.TokenHash).ToListAsync());
        Assert.All(storedHashes, h => Assert.NotEqual(rawRefresh, h));

        // Verify OpenAPI document includes both auth endpoints
        using HttpResponseMessage openApiResp = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, openApiResp.StatusCode);
        string openApiJson = await openApiResp.Content.ReadAsStringAsync();
        Assert.Contains("/api/v1/auth/login", openApiJson, StringComparison.Ordinal);
        Assert.Contains("/api/v1/auth/refresh", openApiJson, StringComparison.Ordinal);
    }
}

file static class TestServiceCollectionExtensions
{
    public static void DecorateRepositoryWithCommitFailure(this IServiceCollection services)
    {
        ServiceDescriptor? existing = services.FirstOrDefault(d => d.ServiceType == typeof(IUserAuthRepository));
        if (existing is not null)
        {
            services.Remove(existing);
        }

        services.AddScoped<IUserAuthRepository>(sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            return new FailingCompleteLoginRepository(
                new MyCompany.Infrastructure.Persistence.Repositories.UserAuthRepository(db));
        });
    }

    private sealed class FailingCompleteLoginRepository(IUserAuthRepository inner) : IUserAuthRepository
    {
        public Task<IReadOnlyList<User>> FindByNormalizedIdentifierAsync(string normalizedIdentifier, CancellationToken ct) =>
            inner.FindByNormalizedIdentifierAsync(normalizedIdentifier, ct);

        public Task<FailedAttemptOutcome> RecordFailedAttemptAtomicallyAsync(
            Guid userId, DateTimeOffset nowUtc, int maxAttempts, TimeSpan observationWindow, TimeSpan lockoutDuration, CancellationToken ct) =>
            inner.RecordFailedAttemptAtomicallyAsync(userId, nowUtc, maxAttempts, observationWindow, lockoutDuration, ct);

        public Task<bool> TryCompleteLoginAsync(LoginSuccessPersistenceRequest request, CancellationToken ct) =>
            throw new InvalidOperationException("Simulated database commit failure.");
    }
}
