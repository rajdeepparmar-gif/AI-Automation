namespace MyCompany.Domain.Constants;

/// <summary>
/// Approved authentication validation limits and user-facing messages (AUTH-001).
/// </summary>
public static class AuthConstants
{
    public const int UsernameMinLength = 3;
    public const int UsernameMaxLength = 50;
    public const int EmailMaxLength = 254;
    public const int EmailLocalPartMaxLength = 64;
    public const int PasswordMaxCodePoints = 128;

    public static class Messages
    {
        public const string IdentifierRequired = "Username or email is required.";
        public const string EmailInvalid = "Please enter a valid email address.";
        public const string UsernameInvalidCharacters = "Username contains invalid characters.";
        public const string UsernameTooLong = "Username must not exceed 50 characters.";
        public const string UsernameTooShort = "Username must contain at least 3 characters.";
        public const string EmailTooLong = "Email must not exceed 254 characters.";
        public const string PasswordRequired = "Password is required.";
        public const string PasswordTooLong = "Password must not exceed 128 characters.";
        public const string RememberMeInvalid = "Remember Me must be a boolean value.";
        public const string InvalidRequestData = "Invalid request data.";
        public const string ValidationFailed = "Validation failed.";
        public const string InvalidCredentials = "Invalid username, email or password.";
        public const string SessionExpired = "Your session has expired. Please log in again.";
        public const string CsrfFailed = "Request verification failed.";
        public const string RateLimitExceeded = "Too many requests. Please try again later.";
        public const string UnexpectedError = "An unexpected error occurred. Please try again later.";
        public const string UnsupportedMediaType = "Unsupported media type.";
        public const string PayloadTooLarge = "Request body is too large.";
        public const string LoginSucceeded = "Login successful.";
        public const string SessionRefreshed = "Session refreshed.";
    }

    public static class Headers
    {
        public const string CsrfProtection = "X-CSRF-Protection";
        public const string RetryAfter = "Retry-After";
    }

    public static class ClaimTypes
    {
        public const string Subject = "sub";
        public const string SessionId = "sid";
        public const string JwtId = "jti";
        public const string SecurityVersion = "sv";
    }
}
