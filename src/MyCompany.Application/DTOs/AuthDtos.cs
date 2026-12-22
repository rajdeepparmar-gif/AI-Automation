namespace MyCompany.Application.DTOs;

public sealed record LoginCommand(
    string? Identifier,
    string? Password,
    bool RememberMe,
    bool RememberMeInvalid = false);

public sealed record LoginUserDto(
    Guid UserId,
    string Username,
    string Email);

public sealed record AuthCookiesPayload(
    string AccessToken,
    DateTimeOffset AccessExpiresAtUtc,
    string RefreshToken,
    DateTimeOffset RefreshExpiresAtUtc,
    bool RememberMe);

public sealed class LoginResult
{
    private LoginResult() { }

    public bool IsSuccess { get; private init; }
    public bool IsValidationError { get; private init; }
    public bool IsUnauthorized { get; private init; }
    public string Message { get; private init; } = string.Empty;
    public IReadOnlyDictionary<string, string[]> ValidationErrors { get; private init; } =
        new Dictionary<string, string[]>();
    public LoginUserDto? User { get; private init; }
    public AuthCookiesPayload? Cookies { get; private init; }

    public static LoginResult Success(string message, LoginUserDto user, AuthCookiesPayload cookies) =>
        new()
        {
            IsSuccess = true,
            Message = message,
            User = user,
            Cookies = cookies
        };

    public static LoginResult ValidationFailed(string message, IReadOnlyDictionary<string, string[]> errors) =>
        new()
        {
            IsValidationError = true,
            Message = message,
            ValidationErrors = errors
        };

    public static LoginResult Unauthorized(string message) =>
        new()
        {
            IsUnauthorized = true,
            Message = message
        };
}

public sealed record RefreshCommand(
    string? RawRefreshToken,
    string? CorrelationId,
    string? ClientIp);

public sealed class RefreshResult
{
    private RefreshResult() { }

    public bool IsSuccess { get; private init; }
    public string Message { get; private init; } = string.Empty;
    public AuthCookiesPayload? Cookies { get; private init; }
    public bool ShouldClearCookies { get; private init; }

    public static RefreshResult Success(string message, AuthCookiesPayload cookies) =>
        new()
        {
            IsSuccess = true,
            Message = message,
            Cookies = cookies
        };

    public static RefreshResult Unauthorized(string message) =>
        new()
        {
            IsSuccess = false,
            Message = message,
            ShouldClearCookies = true
        };
}
