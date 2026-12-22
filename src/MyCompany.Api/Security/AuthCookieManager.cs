using Microsoft.Extensions.Options;
using MyCompany.Application.DTOs;
using MyCompany.Application.Options;

namespace MyCompany.Api.Security;

public sealed class AuthCookieManager(IOptions<AuthCookieOptions> cookieOptions)
{
    private readonly AuthCookieOptions _options = cookieOptions.Value;

    public void AppendAuthCookies(HttpResponse response, AuthCookiesPayload payload)
    {
        SameSiteMode sameSite = ParseSameSite(_options.SameSite);

        var accessOptions = new CookieOptions
        {
            HttpOnly = true,
            Secure = _options.Secure,
            SameSite = sameSite,
            Path = _options.AccessCookiePath,
            Domain = string.IsNullOrWhiteSpace(_options.Domain) ? null : _options.Domain,
            IsEssential = true,
            Expires = null // Access cookie is always non-persistent
        };

        var refreshOptions = new CookieOptions
        {
            HttpOnly = true,
            Secure = _options.Secure,
            SameSite = sameSite,
            Path = _options.RefreshCookiePath,
            Domain = string.IsNullOrWhiteSpace(_options.Domain) ? null : _options.Domain,
            IsEssential = true,
            Expires = payload.RememberMe ? payload.RefreshExpiresAtUtc : null
        };

        response.Cookies.Append(_options.AccessTokenCookieName, payload.AccessToken, accessOptions);
        response.Cookies.Append(_options.RefreshTokenCookieName, payload.RefreshToken, refreshOptions);
    }

    public void ClearAuthCookies(HttpResponse response)
    {
        SameSiteMode sameSite = ParseSameSite(_options.SameSite);
        string? domain = string.IsNullOrWhiteSpace(_options.Domain) ? null : _options.Domain;

        response.Cookies.Delete(_options.AccessTokenCookieName, new CookieOptions
        {
            HttpOnly = true,
            Secure = _options.Secure,
            SameSite = sameSite,
            Path = _options.AccessCookiePath,
            Domain = domain
        });

        response.Cookies.Delete(_options.RefreshTokenCookieName, new CookieOptions
        {
            HttpOnly = true,
            Secure = _options.Secure,
            SameSite = sameSite,
            Path = _options.RefreshCookiePath,
            Domain = domain
        });
    }

    private static SameSiteMode ParseSameSite(string value) =>
        value.ToLowerInvariant() switch
        {
            "lax" => SameSiteMode.Lax,
            "none" => SameSiteMode.None,
            _ => SameSiteMode.Strict
        };
}
