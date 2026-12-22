using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MyCompany.Domain.Constants;
using MyCompany.Domain.Entities;
using MyCompany.IntegrationTests.TestInfrastructure;

namespace MyCompany.IntegrationTests;

public sealed class AuthSessionAndRefreshIntegrationTests(AuthWebApplicationFactory factory)
    : IClassFixture<AuthWebApplicationFactory>
{
    [Fact]
    public async Task RememberMe_TrueVsFalse_ControlsCookiePersistenceAndMaxSessionLifetime()
    {
        User user = await factory.SeedUserAsync("session_u", "session@example.com", "Pass123!");
        using HttpClient client = factory.CreateHttpsClient();

        // Standard (rememberMe = false)
        using HttpResponseMessage stdResp = await client.SendAsync(
            HttpTestHelpers.CreateLoginRequest(new { identifier = "session_u", password = "Pass123!", rememberMe = false }));
        Assert.Equal(HttpStatusCode.OK, stdResp.StatusCode);
        Dictionary<string, ParsedCookie> stdCookies = HttpTestHelpers.ParseSetCookies(stdResp);
        Assert.Null(stdCookies["MyCompany.AccessToken"].Expires);
        Assert.Null(stdCookies["MyCompany.RefreshToken"].Expires);

        // RememberMe = true
        using HttpResponseMessage remResp = await client.SendAsync(
            HttpTestHelpers.CreateLoginRequest(new { identifier = "session_u", password = "Pass123!", rememberMe = true }));
        Assert.Equal(HttpStatusCode.OK, remResp.StatusCode);
        Dictionary<string, ParsedCookie> remCookies = HttpTestHelpers.ParseSetCookies(remResp);
        Assert.Null(remCookies["MyCompany.AccessToken"].Expires);
        Assert.NotNull(remCookies["MyCompany.RefreshToken"].Expires);

        List<AuthSession> sessions = await factory.WithDbAsync(db =>
            db.AuthSessions.Where(s => s.UserId == user.Id).OrderBy(s => s.RememberMe).ToListAsync());
        Assert.Equal(2, sessions.Count);
        Assert.Equal(TimeSpan.FromHours(8), sessions[0].MaxExpiresAtUtc - sessions[0].CreatedAtUtc);
        Assert.Equal(TimeSpan.FromDays(30), sessions[1].MaxExpiresAtUtc - sessions[1].CreatedAtUtc);
    }

    [Fact]
    public async Task ProtectedApi_ValidatesJwtCookieSignatureIssuerExpiryAndServerRevocation()
    {
        User user = await factory.SeedUserAsync("jwt_u", "jwt@example.com", "Pass123!");
        using HttpClient client = factory.CreateHttpsClient();

        using HttpResponseMessage loginResp = await client.SendAsync(
            HttpTestHelpers.CreateLoginRequest(new { identifier = "jwt_u", password = "Pass123!" }));
        string accessJwt = HttpTestHelpers.ParseSetCookies(loginResp)["MyCompany.AccessToken"].Value;

        // 1. Missing cookie -> 401
        using HttpResponseMessage noCookie = await client.GetAsync("/api/test/protected");
        Assert.Equal(HttpStatusCode.Unauthorized, noCookie.StatusCode);

        // 2. Tampered signature -> 401
        string tamperedJwt = accessJwt[..^2] + (accessJwt.EndsWith("AA", StringComparison.Ordinal) ? "BB" : "AA");
        using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/test/protected"))
        {
            req.Headers.Add("Cookie", $"MyCompany.AccessToken={tamperedJwt}");
            using HttpResponseMessage resp = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
        }

        // 2b. Wrong issuer -> 401
        var key = new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(
            System.Text.Encoding.UTF8.GetBytes(AuthWebApplicationFactory.TestSigningKey));
        var creds = new Microsoft.IdentityModel.Tokens.SigningCredentials(
            key, Microsoft.IdentityModel.Tokens.SecurityAlgorithms.HmacSha256);
        DateTime nowUtc = factory.Time.GetUtcNow().UtcDateTime;
        var wrongIssuerJwt = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: "WrongIssuer",
            audience: "MyCompany.Client",
            claims: [new("sub", user.Id.ToString("D")), new("sid", Guid.NewGuid().ToString("D")), new("sv", "1")],
            notBefore: nowUtc,
            expires: nowUtc.AddMinutes(10),
            signingCredentials: creds));
        using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/test/protected"))
        {
            req.Headers.Add("Cookie", $"MyCompany.AccessToken={wrongIssuerJwt}");
            using HttpResponseMessage resp = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
        }

        // 2c. Wrong audience -> 401
        var wrongAudienceJwt = new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: "MyCompany.Api",
            audience: "WrongAudience",
            claims: [new("sub", user.Id.ToString("D")), new("sid", Guid.NewGuid().ToString("D")), new("sv", "1")],
            notBefore: nowUtc,
            expires: nowUtc.AddMinutes(10),
            signingCredentials: creds));
        using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/test/protected"))
        {
            req.Headers.Add("Cookie", $"MyCompany.AccessToken={wrongAudienceJwt}");
            using HttpResponseMessage resp = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
        }

        // 3. Valid cookie -> 200
        using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/test/protected"))
        {
            req.Headers.Add("Cookie", $"MyCompany.AccessToken={accessJwt}");
            using HttpResponseMessage resp = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        }

        // 4. Advance past 15-minute JWT lifetime -> 401
        factory.Time.Advance(TimeSpan.FromMinutes(16));
        using (var req = new HttpRequestMessage(HttpMethod.Get, "/api/test/protected"))
        {
            req.Headers.Add("Cookie", $"MyCompany.AccessToken={accessJwt}");
            using HttpResponseMessage resp = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
        }
    }

    [Fact]
    public async Task Refresh_AfterJwtExpiry_RotatesTokensAndDetectsReuseToRevokeFamily()
    {
        await factory.SeedUserAsync("refresh_u", "refresh@example.com", "Pass123!");
        using HttpClient client = factory.CreateHttpsClient();

        using HttpResponseMessage loginResp = await client.SendAsync(
            HttpTestHelpers.CreateLoginRequest(new { identifier = "refresh_u", password = "Pass123!", rememberMe = true }));
        string originalRefresh = HttpTestHelpers.ParseSetCookies(loginResp)["MyCompany.RefreshToken"].Value;

        // Access JWT expires after 15 minutes; refresh still succeeds
        factory.Time.Advance(TimeSpan.FromMinutes(20));

        using HttpResponseMessage refreshResp = await client.SendAsync(
            HttpTestHelpers.CreateRefreshRequest(originalRefresh));
        Assert.Equal(HttpStatusCode.OK, refreshResp.StatusCode);

        Dictionary<string, ParsedCookie> rotatedCookies = HttpTestHelpers.ParseSetCookies(refreshResp);
        string rotatedRefresh = rotatedCookies["MyCompany.RefreshToken"].Value;
        string rotatedAccess = rotatedCookies["MyCompany.AccessToken"].Value;
        Assert.NotEqual(originalRefresh, rotatedRefresh);
        Assert.NotNull(rotatedCookies["MyCompany.RefreshToken"].Expires); // RememberMe persistence preserved

        // New access JWT grants protected API access
        using (var protectedReq = new HttpRequestMessage(HttpMethod.Get, "/api/test/protected"))
        {
            protectedReq.Headers.Add("Cookie", $"MyCompany.AccessToken={rotatedAccess}");
            using HttpResponseMessage protectedResp = await client.SendAsync(protectedReq);
            Assert.Equal(HttpStatusCode.OK, protectedResp.StatusCode);
        }

        // L-T20: Reusing previously consumed originalRefresh revokes the ENTIRE session family (including rotatedRefresh!)
        using HttpResponseMessage reuseResp = await client.SendAsync(
            HttpTestHelpers.CreateRefreshRequest(originalRefresh));
        Assert.Equal(HttpStatusCode.Unauthorized, reuseResp.StatusCode);
        using JsonDocument reuseDoc = JsonDocument.Parse(await reuseResp.Content.ReadAsStringAsync());
        Assert.Equal(AuthConstants.Messages.SessionExpired, reuseDoc.RootElement.GetProperty("message").GetString());

        // Cookies cleared on failed refresh
        Dictionary<string, ParsedCookie> cleared = HttpTestHelpers.ParseSetCookies(reuseResp);
        Assert.Equal(string.Empty, cleared["MyCompany.RefreshToken"].Value);

        // Replacement token is now revoked too!
        using HttpResponseMessage afterRevokeResp = await client.SendAsync(
            HttpTestHelpers.CreateRefreshRequest(rotatedRefresh));
        Assert.Equal(HttpStatusCode.Unauthorized, afterRevokeResp.StatusCode);

        // Even the unexpired rotatedAccess JWT is rejected on protected API because session was revoked server-side!
        using (var protectedAfterRevoke = new HttpRequestMessage(HttpMethod.Get, "/api/test/protected"))
        {
            protectedAfterRevoke.Headers.Add("Cookie", $"MyCompany.AccessToken={rotatedAccess}");
            using HttpResponseMessage resp = await client.SendAsync(protectedAfterRevoke);
            Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
        }
    }

    [Fact]
    public async Task Refresh_CapsFinalJwtAtRemainingSessionAndRejectsAtMaxExpiry()
    {
        await factory.SeedUserAsync("cap_u", "cap@example.com", "Pass123!");
        using HttpClient client = factory.CreateHttpsClient();

        using HttpResponseMessage loginResp = await client.SendAsync(
            HttpTestHelpers.CreateLoginRequest(new { identifier = "cap_u", password = "Pass123!", rememberMe = false }));
        string refresh1 = HttpTestHelpers.ParseSetCookies(loginResp)["MyCompany.RefreshToken"].Value;

        // Advance 7h 56m (4 minutes left in 8-hour standard session)
        factory.Time.Advance(TimeSpan.FromHours(7) + TimeSpan.FromMinutes(56));

        using HttpResponseMessage refreshResp = await client.SendAsync(
            HttpTestHelpers.CreateRefreshRequest(refresh1));
        Assert.Equal(HttpStatusCode.OK, refreshResp.StatusCode);

        Dictionary<string, ParsedCookie> cookies = HttpTestHelpers.ParseSetCookies(refreshResp);
        var jwt = new JwtSecurityTokenHandler().ReadJwtToken(cookies["MyCompany.AccessToken"].Value);
        TimeSpan remainingJwtLife = jwt.ValidTo - factory.Time.GetUtcNow().UtcDateTime;
        Assert.True(remainingJwtLife <= TimeSpan.FromMinutes(4));
        Assert.True(remainingJwtLife > TimeSpan.FromMinutes(3));

        // Advance past 8h max session expiry -> refresh rejected (L-T21)
        factory.Time.Advance(TimeSpan.FromMinutes(5));
        using HttpResponseMessage expiredResp = await client.SendAsync(
            HttpTestHelpers.CreateRefreshRequest(cookies["MyCompany.RefreshToken"].Value));
        Assert.Equal(HttpStatusCode.Unauthorized, expiredResp.StatusCode);
    }

    [Fact]
    public async Task Refresh_WhenAccountDisabledOrSecurityVersionIncremented_RejectsAndRevokes()
    {
        User user1 = await factory.SeedUserAsync("disable_r", "disabler@example.com", "Pass123!");
        User user2 = await factory.SeedUserAsync("reset_r", "resetr@example.com", "Pass123!");
        using HttpClient client = factory.CreateHttpsClient();

        string refresh1 = HttpTestHelpers.ParseSetCookies(await client.SendAsync(
            HttpTestHelpers.CreateLoginRequest(new { identifier = "disable_r", password = "Pass123!" })))["MyCompany.RefreshToken"].Value;

        string refresh2 = HttpTestHelpers.ParseSetCookies(await client.SendAsync(
            HttpTestHelpers.CreateLoginRequest(new { identifier = "reset_r", password = "Pass123!" })))["MyCompany.RefreshToken"].Value;

        await factory.WithDbAsync(async db =>
        {
            User u1 = await db.Users.SingleAsync(u => u.Id == user1.Id);
            u1.IsActive = false;

            User u2 = await db.Users.SingleAsync(u => u.Id == user2.Id);
            u2.SecurityVersion += 1; // Simulates password reset invalidation

            await db.SaveChangesAsync();
        });

        using HttpResponseMessage resp1 = await client.SendAsync(HttpTestHelpers.CreateRefreshRequest(refresh1));
        Assert.Equal(HttpStatusCode.Unauthorized, resp1.StatusCode);

        using HttpResponseMessage resp2 = await client.SendAsync(HttpTestHelpers.CreateRefreshRequest(refresh2));
        Assert.Equal(HttpStatusCode.Unauthorized, resp2.StatusCode);
    }
}
