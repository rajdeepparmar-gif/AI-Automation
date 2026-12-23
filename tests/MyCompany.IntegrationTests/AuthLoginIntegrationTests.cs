using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MyCompany.Domain.Constants;
using MyCompany.Domain.Entities;
using MyCompany.IntegrationTests.TestInfrastructure;

namespace MyCompany.IntegrationTests;

public sealed class AuthLoginIntegrationTests(AuthWebApplicationFactory factory)
    : IClassFixture<AuthWebApplicationFactory>
{
    [Fact]
    public async Task Login_WithValidUsername_Returns200SetsCookiesAndUpdatesDb()
    {
        User user = await factory.SeedUserAsync("alice_01", "alice01@example.com", "CorrectPass!1");
        using HttpClient client = factory.CreateHttpsClient();

        using HttpResponseMessage response = await client.SendAsync(
            HttpTestHelpers.CreateLoginRequest(new { identifier = "alice_01", password = "CorrectPass!1" }));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());

        string body = await response.Content.ReadAsStringAsync();
        using JsonDocument doc = JsonDocument.Parse(body);
        Assert.Equal(AuthConstants.Messages.LoginSucceeded, doc.RootElement.GetProperty("message").GetString());
        JsonElement data = doc.RootElement.GetProperty("data");
        Assert.Equal(user.Id, data.GetProperty("userId").GetGuid());
        Assert.Equal("alice_01", data.GetProperty("username").GetString());
        Assert.Equal("alice01@example.com", data.GetProperty("email").GetString());
        Assert.DoesNotContain("token", body, StringComparison.OrdinalIgnoreCase);

        Dictionary<string, ParsedCookie> cookies = HttpTestHelpers.ParseSetCookies(response);
        Assert.True(cookies.TryGetValue("MyCompany.AccessToken", out ParsedCookie? access));
        Assert.True(cookies.TryGetValue("MyCompany.RefreshToken", out ParsedCookie? refresh));
        Assert.True(access.HttpOnly);
        Assert.True(access.Secure);
        Assert.Equal("/", access.Path);
        Assert.Equal("strict", access.SameSite, ignoreCase: true);
        Assert.Null(access.Expires);

        Assert.True(refresh.HttpOnly);
        Assert.True(refresh.Secure);
        Assert.Equal("/api/v1/auth", refresh.Path);
        Assert.Equal("strict", refresh.SameSite, ignoreCase: true);
        Assert.Null(refresh.Expires); // rememberMe omitted => default false => non-persistent

        User dbUser = await factory.WithDbAsync(db => db.Users.SingleAsync(u => u.Id == user.Id));
        Assert.Equal(factory.Time.GetUtcNow(), dbUser.LastLoginAtUtc);
        Assert.Equal(0, dbUser.FailedLoginCount);
    }

    [Fact]
    public async Task Login_WithValidEmailAndCaseInsensitiveUsername_Succeeds()
    {
        await factory.SeedUserAsync("Bob.User", "bob.user@example.com", "PassWord!2");
        using HttpClient client = factory.CreateHttpsClient();

        using HttpResponseMessage emailResp = await client.SendAsync(
            HttpTestHelpers.CreateLoginRequest(new { identifier = "  BOB.USER@EXAMPLE.COM  ", password = "PassWord!2" }));
        Assert.Equal(HttpStatusCode.OK, emailResp.StatusCode);

        using HttpResponseMessage userResp = await client.SendAsync(
            HttpTestHelpers.CreateLoginRequest(new { identifier = "  bob.user  ", password = "PassWord!2" }));
        Assert.Equal(HttpStatusCode.OK, userResp.StatusCode);
    }

    [Fact]
    public async Task Login_LegacyShortPassword_IsAcceptedWhenHashMatches()
    {
        await factory.SeedUserAsync("legacy_u", "legacy@example.com", "ab");
        using HttpClient client = factory.CreateHttpsClient();

        using HttpResponseMessage resp = await client.SendAsync(
            HttpTestHelpers.CreateLoginRequest(new { identifier = "legacy_u", password = "ab" }));

        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
    }

    [Theory]
    [InlineData("{\"identifier\":\"\",\"password\":\"abc\"}", "identifier", AuthConstants.Messages.IdentifierRequired)]
    [InlineData("{\"identifier\":\"   \",\"password\":\"abc\"}", "identifier", AuthConstants.Messages.IdentifierRequired)]
    [InlineData("{\"identifier\":\"ab\",\"password\":\"abc\"}", "identifier", AuthConstants.Messages.UsernameTooShort)]
    [InlineData("{\"identifier\":\"user$name\",\"password\":\"abc\"}", "identifier", AuthConstants.Messages.UsernameInvalidCharacters)]
    [InlineData("{\"identifier\":\"bad@@example.com\",\"password\":\"abc\"}", "identifier", AuthConstants.Messages.EmailInvalid)]
    [InlineData("{\"identifier\":\"validuser\",\"password\":\"\"}", "password", AuthConstants.Messages.PasswordRequired)]
    [InlineData("{\"identifier\":\"validuser\",\"password\":\"abc\",\"rememberMe\":\"true\"}", "rememberMe", AuthConstants.Messages.RememberMeInvalid)]
    [InlineData("{\"identifier\":\"validuser\",\"password\":\"abc\",\"rememberMe\":1}", "rememberMe", AuthConstants.Messages.RememberMeInvalid)]
    [InlineData("{\"identifier\":\"validuser\",\"password\":\"abc\",\"rememberMe\":null}", "rememberMe", AuthConstants.Messages.RememberMeInvalid)]
    public async Task Login_InvalidFieldInputs_Return400FieldSpecificMessages(
        string jsonBody,
        string expectedField,
        string expectedMessage)
    {
        using HttpClient client = factory.CreateHttpsClient();

        using HttpResponseMessage resp = await client.SendAsync(
            HttpTestHelpers.CreateRawLoginRequest(jsonBody));

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        using JsonDocument doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        JsonElement errors = doc.RootElement.GetProperty("errors");
        string[] messages = errors.GetProperty(expectedField).EnumerateArray().Select(e => e.GetString()!).ToArray();
        Assert.Contains(expectedMessage, messages);
        Assert.Empty(HttpTestHelpers.ParseSetCookies(resp));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{not-json")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"identifier\":123,\"password\":\"abc\"}")]
    [InlineData("{\"identifier\":\"abc\",\"password\":999}")]
    public async Task Login_MalformedJsonOrWrongFieldTypes_Returns400LV08(string rawBody)
    {
        using HttpClient client = factory.CreateHttpsClient();

        using HttpResponseMessage resp = await client.SendAsync(
            HttpTestHelpers.CreateRawLoginRequest(rawBody));

        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        using JsonDocument doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        Assert.Equal(AuthConstants.Messages.InvalidRequestData, doc.RootElement.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Login_UnsupportedMediaTypeAndOversizedBody_Return415And413()
    {
        using HttpClient client = factory.CreateHttpsClient();

        using HttpResponseMessage resp415 = await client.SendAsync(
            HttpTestHelpers.CreateRawLoginRequest("{\"identifier\":\"abc\",\"password\":\"123\"}", contentType: "text/plain"));
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, resp415.StatusCode);

        string hugeBody = "{\"identifier\":\"" + new string('a', 20_000) + "\",\"password\":\"123\"}";
        using HttpResponseMessage resp413 = await client.SendAsync(
            HttpTestHelpers.CreateRawLoginRequest(hugeBody, contentType: "application/json"));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, resp413.StatusCode);
    }

    [Fact]
    public async Task Login_UnknownDisabledDeletedAndWrongPassword_ReturnIdenticalGeneric401()
    {
        await factory.SeedUserAsync("active_u", "active@example.com", "GoodPass1!");
        await factory.SeedUserAsync("disabled_u", "disabled@example.com", "GoodPass1!", isActive: false);
        await factory.SeedUserAsync("deleted_u", "deleted@example.com", "GoodPass1!", isDeleted: true);
        using HttpClient client = factory.CreateHttpsClient();

        string[] bodies =
        [
            await SendAndGetBody(client, "unknown_u", "GoodPass1!"),
            await SendAndGetBody(client, "active_u", "WrongPass1!"),
            await SendAndGetBody(client, "active_u", "' OR 1=1 --"),
            await SendAndGetBody(client, "disabled_u", "GoodPass1!"),
            await SendAndGetBody(client, "deleted_u", "GoodPass1!"),
            await SendAndGetBody(client, "'OR'1=1@example.com", "GoodPass1!")
        ];

        foreach (string b in bodies)
        {
            using JsonDocument doc = JsonDocument.Parse(b);
            Assert.Equal(AuthConstants.Messages.InvalidCredentials, doc.RootElement.GetProperty("message").GetString());
        }

        Assert.Single(bodies.Distinct());
    }

    [Fact]
    public async Task Login_LockoutAcrossUsernameAndEmail_LocksAt5AndResetsAfterExpiry()
    {
        User user = await factory.SeedUserAsync("lockuser", "lockuser@example.com", "RightPass!1");
        using HttpClient client = factory.CreateHttpsClient();

        // Alternate username and email failed attempts
        for (int i = 0; i < 5; i++)
        {
            string id = i % 2 == 0 ? "lockuser" : "lockuser@example.com";
            using HttpResponseMessage r = await client.SendAsync(
                HttpTestHelpers.CreateLoginRequest(new { identifier = id, password = "Wrong!" }));
            Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        }

        User lockedUser = await factory.WithDbAsync(db => db.Users.SingleAsync(u => u.Id == user.Id));
        Assert.Equal(5, lockedUser.FailedLoginCount);
        Assert.NotNull(lockedUser.LockoutEndUtc);
        DateTimeOffset initialLockEnd = lockedUser.LockoutEndUtc!.Value;

        // Correct password during lockout must still return 401 and must NOT extend lockout
        factory.Time.Advance(TimeSpan.FromMinutes(5));
        using (HttpResponseMessage duringLock = await client.SendAsync(
            HttpTestHelpers.CreateLoginRequest(new { identifier = "lockuser", password = "RightPass!1" })))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, duringLock.StatusCode);
        }

        User stillLocked = await factory.WithDbAsync(db => db.Users.SingleAsync(u => u.Id == user.Id));
        Assert.Equal(initialLockEnd, stillLocked.LockoutEndUtc);

        // Advance past 15-minute lockout -> valid login succeeds and resets failure state
        factory.Time.Advance(TimeSpan.FromMinutes(11));
        using HttpResponseMessage afterLock = await client.SendAsync(
            HttpTestHelpers.CreateLoginRequest(new { identifier = "lockuser@example.com", password = "RightPass!1" }));
        Assert.Equal(HttpStatusCode.OK, afterLock.StatusCode);

        User resetUser = await factory.WithDbAsync(db => db.Users.SingleAsync(u => u.Id == user.Id));
        Assert.Equal(0, resetUser.FailedLoginCount);
        Assert.Null(resetUser.LockoutEndUtc);
        Assert.Null(resetUser.FailedLoginWindowStartUtc);
    }

    [Fact]
    public async Task Login_WithoutCsrfOrOriginHeaders_StoresTokensInHttpOnlyCookiesOnlyOnSuccess()
    {
        await factory.SeedUserAsync("api_client_u", "apiclient@example.com", "RightPass!1");
        using HttpClient client = factory.CreateHttpsClient();

        using HttpResponseMessage failedResp = await client.SendAsync(
            HttpTestHelpers.CreateLoginRequest(
                new { identifier = "api_client_u", password = "WrongPassword!", rememberMe = true },
                origin: null,
                csrfHeader: null));

        Assert.Equal(HttpStatusCode.Unauthorized, failedResp.StatusCode);
        Assert.Empty(HttpTestHelpers.ParseSetCookies(failedResp));

        using HttpResponseMessage successResp = await client.SendAsync(
            HttpTestHelpers.CreateLoginRequest(
                new { identifier = "api_client_u", password = "RightPass!1", rememberMe = true },
                origin: null,
                csrfHeader: null));

        Assert.Equal(HttpStatusCode.OK, successResp.StatusCode);
        string body = await successResp.Content.ReadAsStringAsync();
        Assert.DoesNotContain("token", body, StringComparison.OrdinalIgnoreCase);

        Dictionary<string, ParsedCookie> cookies = HttpTestHelpers.ParseSetCookies(successResp);
        Assert.True(cookies.TryGetValue("MyCompany.AccessToken", out ParsedCookie? access));
        Assert.True(cookies.TryGetValue("MyCompany.RefreshToken", out ParsedCookie? refresh));
        Assert.True(access.HttpOnly);
        Assert.True(access.Secure);
        Assert.Equal("/", access.Path);
        Assert.Equal("strict", access.SameSite, ignoreCase: true);
        Assert.Null(access.Expires);
        Assert.False(string.IsNullOrWhiteSpace(access.Value));

        Assert.True(refresh.HttpOnly);
        Assert.True(refresh.Secure);
        Assert.Equal("/api/v1/auth", refresh.Path);
        Assert.Equal("strict", refresh.SameSite, ignoreCase: true);
        Assert.NotNull(refresh.Expires);
        Assert.False(string.IsNullOrWhiteSpace(refresh.Value));
    }

    private static async Task<string> SendAndGetBody(HttpClient client, string identifier, string password)
    {
        using HttpResponseMessage resp = await client.SendAsync(
            HttpTestHelpers.CreateLoginRequest(new { identifier, password }));
        Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
        Assert.Empty(HttpTestHelpers.ParseSetCookies(resp));
        return await resp.Content.ReadAsStringAsync();
    }
}
