using System.IdentityModel.Tokens.Jwt;
using Microsoft.Extensions.Options;
using MyCompany.Application.Options;
using MyCompany.Domain.Constants;
using MyCompany.Domain.Entities;
using MyCompany.Infrastructure.Security;

namespace MyCompany.UnitTests;

public sealed class TokenServiceTests
{
    private readonly TokenService _sut = new(Microsoft.Extensions.Options.Options.Create(new JwtOptions
    {
        Issuer = "MyCompany.Test",
        Audience = "MyCompany.Client",
        SigningKey = "UnitTestSigningKey-AtLeast32BytesLong-2026!",
        AccessTokenLifetimeMinutes = 15
    }));

    [Fact]
    public void GenerateAccessToken_ContainsMinimalClaimsAndValidExpiry()
    {
        var user = new User
        {
            Id = Guid.NewGuid(),
            Username = "alice",
            Email = "alice@example.com",
            PasswordHash = "secret-hash",
            SecurityVersion = 3
        };
        Guid sessionId = Guid.NewGuid();
        DateTimeOffset now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
        DateTimeOffset exp = now.AddMinutes(15);

        string jwt = _sut.GenerateAccessToken(user, sessionId, now, exp);
        var parsed = new JwtSecurityTokenHandler().ReadJwtToken(jwt);

        Assert.Equal("HS256", parsed.Header.Alg);
        Assert.Equal("MyCompany.Test", parsed.Issuer);
        Assert.Contains("MyCompany.Client", parsed.Audiences);
        Assert.Equal(user.Id.ToString("D"), parsed.Claims.First(c => c.Type == AuthConstants.ClaimTypes.Subject).Value);
        Assert.Equal(sessionId.ToString("D"), parsed.Claims.First(c => c.Type == AuthConstants.ClaimTypes.SessionId).Value);
        Assert.Equal("3", parsed.Claims.First(c => c.Type == AuthConstants.ClaimTypes.SecurityVersion).Value);
        Assert.False(string.IsNullOrWhiteSpace(parsed.Claims.First(c => c.Type == AuthConstants.ClaimTypes.JwtId).Value));
        Assert.DoesNotContain("secret-hash", jwt, StringComparison.Ordinal);
        Assert.Equal(exp.UtcDateTime, parsed.ValidTo);
    }

    [Fact]
    public void GenerateRefreshToken_ProducesDistinctHighEntropyTokensAndDeterministicHashes()
    {
        string token1 = _sut.GenerateRefreshToken();
        string token2 = _sut.GenerateRefreshToken();

        Assert.NotEqual(token1, token2);
        Assert.True(token1.Length >= 40);

        string hash1 = _sut.HashRefreshToken(token1);
        string hash1Again = _sut.HashRefreshToken(token1);
        Assert.Equal(hash1, hash1Again);
        Assert.Equal(64, hash1.Length);
        Assert.NotEqual(token1, hash1);
    }
}
