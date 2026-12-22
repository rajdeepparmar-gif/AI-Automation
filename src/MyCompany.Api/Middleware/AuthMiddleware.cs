using System.Text.Json;
using Microsoft.Extensions.Options;
using MyCompany.Api.Contracts;
using MyCompany.Application.Options;
using MyCompany.Domain.Constants;

namespace MyCompany.Api.Middleware;

/// <summary>
/// Enforces HTTPS (when configured) and request body size limits on auth endpoints in both Kestrel and TestServer.
/// </summary>
public sealed class AuthRequestGuardMiddleware(
    RequestDelegate next,
    IOptions<AuthSecurityOptions> securityOptions)
{
    private readonly AuthSecurityOptions _securityOptions = securityOptions.Value;

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Request.Path.StartsWithSegments("/api/v1/auth", StringComparison.OrdinalIgnoreCase))
        {
            if (_securityOptions.RequireHttps && !context.Request.IsHttps)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                context.Response.Headers.CacheControl = "no-store";
                await context.Response.WriteAsJsonAsync(new ApiMessageResponse(AuthConstants.Messages.InvalidRequestData));
                return;
            }

            int maxBytes = _securityOptions.MaxRequestBodyBytes;
            if (context.Request.ContentLength.HasValue && context.Request.ContentLength.Value > maxBytes)
            {
                await WritePayloadTooLargeAsync(context);
                return;
            }

            if (context.Request.Body.CanRead && !context.Request.ContentLength.HasValue)
            {
                // Buffer up to maxBytes + 1 to enforce limit on chunked requests without Content-Length
                using var limitedBuffer = new MemoryStream();
                byte[] chunk = new byte[4096];
                int totalRead = 0;
                int bytesRead;

                while ((bytesRead = await context.Request.Body.ReadAsync(chunk, context.RequestAborted)) > 0)
                {
                    totalRead += bytesRead;
                    if (totalRead > maxBytes)
                    {
                        await WritePayloadTooLargeAsync(context);
                        return;
                    }

                    limitedBuffer.Write(chunk, 0, bytesRead);
                }

                limitedBuffer.Position = 0;
                context.Request.Body = limitedBuffer;
                await next(context);
                return;
            }
        }

        await next(context);
    }

    private static async Task WritePayloadTooLargeAsync(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers.Pragma = "no-cache";
        await context.Response.WriteAsJsonAsync(new ApiMessageResponse(AuthConstants.Messages.PayloadTooLarge));
    }
}

/// <summary>
/// Ensures unhandled exceptions never leak stack traces, SQL details, or partial cookies.
/// </summary>
public sealed class GlobalExceptionMiddleware(
    RequestDelegate next,
    ILogger<GlobalExceptionMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (Exception ex) when (!context.Response.HasStarted)
        {
            logger.LogError(
                ex,
                "Unhandled exception during request. Method={Method}, Path={Path}, TraceIdentifier={TraceIdentifier}",
                context.Request.Method,
                context.Request.Path,
                context.TraceIdentifier);

            context.Response.Clear();
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.Pragma = "no-cache";
            context.Response.ContentType = "application/json";

            await context.Response.WriteAsync(
                JsonSerializer.Serialize(
                    new ApiMessageResponse(AuthConstants.Messages.UnexpectedError),
                    new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        }
    }
}
