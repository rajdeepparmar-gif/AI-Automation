namespace MyCompany.Application.Options;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    public string Issuer { get; set; } = "MyCompany.Api";
    public string Audience { get; set; } = "MyCompany.Client";
    public string SigningKey { get; set; } = string.Empty;
    public int AccessTokenLifetimeMinutes { get; set; } = 15;
}

public sealed class AuthSessionOptions
{
    public const string SectionName = "AuthSession";

    public int StandardMaxLifetimeHours { get; set; } = 8;
    public int RememberMeMaxLifetimeDays { get; set; } = 30;
}

public sealed class LockoutOptions
{
    public const string SectionName = "AuthLockout";

    public int MaxFailedAttempts { get; set; } = 5;
    public int ObservationWindowMinutes { get; set; } = 15;
    public int LockoutDurationMinutes { get; set; } = 15;
}

public sealed class AuthCookieOptions
{
    public const string SectionName = "AuthCookies";

    public string AccessTokenCookieName { get; set; } = "MyCompany.AccessToken";
    public string RefreshTokenCookieName { get; set; } = "MyCompany.RefreshToken";
    public string AccessCookiePath { get; set; } = "/";
    public string RefreshCookiePath { get; set; } = "/api/v1/auth";
    public string? Domain { get; set; }
    public string SameSite { get; set; } = "Strict";
    public bool Secure { get; set; } = true;
}

public sealed class AuthSecurityOptions
{
    public const string SectionName = "AuthSecurity";

    public int MaxRequestBodyBytes { get; set; } = 16_384;
    public bool RequireHttps { get; set; } = true;
}

public sealed class AuthRateLimitOptions
{
    public const string SectionName = "AuthRateLimiting";

    public int LoginPermitLimit { get; set; } = 20;
    public int LoginWindowSeconds { get; set; } = 60;
    public int RefreshPermitLimit { get; set; } = 30;
    public int RefreshWindowSeconds { get; set; } = 60;
}
