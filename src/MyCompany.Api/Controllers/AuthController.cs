using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using MyCompany.Api.Contracts;
using MyCompany.Api.Filters;
using MyCompany.Api.Security;
using MyCompany.Application.Abstractions;
using MyCompany.Application.DTOs;
using MyCompany.Application.Options;
using MyCompany.Domain.Constants;

namespace MyCompany.Api.Controllers;

[ApiController]
[Route("api/v1/auth")]
public sealed class AuthController(
    IAuthService authService,
    AuthCookieManager cookieManager,
    IOptions<AuthCookieOptions> cookieOptions) : ControllerBase
{
    private readonly AuthCookieOptions _cookieOptions = cookieOptions.Value;

    /// <summary>
    /// Authenticates an existing user with username or email and password, establishing a bounded JWT + refresh cookie session.
    /// </summary>
    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("login")]
    [ServiceFilter(typeof(AuthCsrfValidationFilter))]
    [ServiceFilter(typeof(RequireJsonContentTypeFilter))]
    [ProducesResponseType(typeof(ApiDataResponse<LoginUserDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiValidationErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status413PayloadTooLarge)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status415UnsupportedMediaType)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Login([FromBody] LoginRequest? request, CancellationToken ct)
    {
        SetNoStoreHeaders();

        if (request is null)
        {
            return BadRequest(new ApiMessageResponse(AuthConstants.Messages.InvalidRequestData));
        }

        var command = new LoginCommand(
            Identifier: request.Identifier,
            Password: request.Password,
            RememberMe: request.RememberMe,
            RememberMeInvalid: request.RememberMeInvalid);

        string? clientIp = HttpContext.Connection.RemoteIpAddress?.ToString();
        LoginResult result = await authService.LoginAsync(command, HttpContext.TraceIdentifier, clientIp, ct);

        if (result.IsValidationError)
        {
            return BadRequest(new ApiValidationErrorResponse(result.Message, result.ValidationErrors));
        }

        if (result.IsUnauthorized || result.User is null || result.Cookies is null)
        {
            return Unauthorized(new ApiMessageResponse(AuthConstants.Messages.InvalidCredentials));
        }

        cookieManager.AppendAuthCookies(Response, result.Cookies);
        return Ok(new ApiDataResponse<LoginUserDto>(result.Message, result.User));
    }

    /// <summary>
    /// Renews an authenticated session using the HttpOnly refresh cookie and rotates the refresh token.
    /// </summary>
    [HttpPost("refresh")]
    [AllowAnonymous]
    [EnableRateLimiting("refresh")]
    [ServiceFilter(typeof(AuthCsrfValidationFilter))]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ApiMessageResponse), StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> Refresh(CancellationToken ct)
    {
        SetNoStoreHeaders();

        Request.Cookies.TryGetValue(_cookieOptions.RefreshTokenCookieName, out string? rawRefreshToken);
        string? clientIp = HttpContext.Connection.RemoteIpAddress?.ToString();

        RefreshResult result = await authService.RefreshAsync(
            new RefreshCommand(rawRefreshToken, HttpContext.TraceIdentifier, clientIp),
            ct);

        if (!result.IsSuccess || result.Cookies is null)
        {
            if (result.ShouldClearCookies)
            {
                cookieManager.ClearAuthCookies(Response);
            }

            return Unauthorized(new ApiMessageResponse(result.Message));
        }

        cookieManager.AppendAuthCookies(Response, result.Cookies);
        return Ok(new ApiMessageResponse(result.Message));
    }

    private void SetNoStoreHeaders()
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers.Pragma = "no-cache";
    }
}
