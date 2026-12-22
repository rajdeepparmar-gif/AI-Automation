using System.Buffers.Text;
using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using MyCompany.Application.Abstractions;
using MyCompany.Application.Options;
using MyCompany.Domain.Constants;
using MyCompany.Domain.Entities;

namespace MyCompany.Infrastructure.Security;

public sealed class TokenService(IOptions<JwtOptions> jwtOptions) : ITokenService
{
    private readonly JwtOptions _jwtOptions = jwtOptions.Value;

    public string GenerateAccessToken(
        User user,
        Guid sessionId,
        DateTimeOffset issuedAtUtc,
        DateTimeOffset expiresAtUtc)
    {
        byte[] keyBytes = Encoding.UTF8.GetBytes(_jwtOptions.SigningKey);
        if (keyBytes.Length < 32)
        {
            throw new InvalidOperationException("JWT signing key must be at least 32 bytes (256 bits).");
        }

        var securityKey = new SymmetricSecurityKey(keyBytes);
        var credentials = new SigningCredentials(securityKey, SecurityAlgorithms.HmacSha256);

        Claim[] claims =
        [
            new(AuthConstants.ClaimTypes.Subject, user.Id.ToString("D")),
            new(AuthConstants.ClaimTypes.SessionId, sessionId.ToString("D")),
            new(AuthConstants.ClaimTypes.JwtId, Guid.NewGuid().ToString("D")),
            new(AuthConstants.ClaimTypes.SecurityVersion, user.SecurityVersion.ToString(CultureInfo.InvariantCulture))
        ];

        var token = new JwtSecurityToken(
            issuer: _jwtOptions.Issuer,
            audience: _jwtOptions.Audience,
            claims: claims,
            notBefore: issuedAtUtc.UtcDateTime,
            expires: expiresAtUtc.UtcDateTime,
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public string GenerateRefreshToken()
    {
        byte[] randomBytes = RandomNumberGenerator.GetBytes(32);
        return Base64Url.EncodeToString(randomBytes);
    }

    public string HashRefreshToken(string rawRefreshToken)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(rawRefreshToken));
        return Convert.ToHexStringLower(hash);
    }
}
