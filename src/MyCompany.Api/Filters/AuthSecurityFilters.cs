using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using MyCompany.Api.Contracts;
using MyCompany.Domain.Constants;

namespace MyCompany.Api.Filters;

/// <summary>
/// Validates Origin/Referer against the strict CORS allowlist and enforces the X-CSRF-Protection header before model binding.
/// </summary>
public sealed class AuthCsrfValidationFilter(IConfiguration configuration) : IAsyncResourceFilter, IOrderedFilter
{
    private readonly HashSet<string> _allowedOrigins = BuildAllowedOrigins(configuration);

    public int Order => -200;

    public Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        HttpRequest request = context.HttpContext.Request;
        HttpResponse response = context.HttpContext.Response;

        if (!request.Headers.TryGetValue(AuthConstants.Headers.CsrfProtection, out var csrfValues) ||
            string.IsNullOrWhiteSpace(csrfValues.ToString()))
        {
            return RejectAsync(context, response);
        }

        string? originToValidate = null;
        if (request.Headers.TryGetValue("Origin", out var originValues))
        {
            string rawOrigin = originValues.ToString().Trim();
            if (string.Equals(rawOrigin, "null", StringComparison.OrdinalIgnoreCase))
            {
                return RejectAsync(context, response);
            }

            originToValidate = NormalizeOrigin(rawOrigin);
        }
        else if (request.Headers.TryGetValue("Referer", out var refererValues))
        {
            string rawReferer = refererValues.ToString().Trim();
            if (string.Equals(rawReferer, "null", StringComparison.OrdinalIgnoreCase))
            {
                return RejectAsync(context, response);
            }

            originToValidate = NormalizeOrigin(rawReferer);
        }

        if (originToValidate is null || !_allowedOrigins.Contains(originToValidate))
        {
            return RejectAsync(context, response);
        }

        return next();
    }

    private static Task RejectAsync(ResourceExecutingContext context, HttpResponse response)
    {
        response.Headers.CacheControl = "no-store";
        response.Headers.Pragma = "no-cache";
        context.Result = new ObjectResult(new ApiMessageResponse(AuthConstants.Messages.CsrfFailed))
        {
            StatusCode = StatusCodes.Status403Forbidden
        };
        return Task.CompletedTask;
    }

    private static HashSet<string> BuildAllowedOrigins(IConfiguration configuration)
    {
        string[] configured = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string item in configured)
        {
            string? normalized = NormalizeOrigin(item);
            if (normalized is not null)
            {
                set.Add(normalized);
            }
        }

        return set;
    }

    private static string? NormalizeOrigin(string? uriText)
    {
        if (string.IsNullOrWhiteSpace(uriText))
        {
            return null;
        }

        if (!Uri.TryCreate(uriText, UriKind.Absolute, out Uri? uri))
        {
            return null;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return uri.IsDefaultPort
            ? $"{uri.Scheme}://{uri.Host}".ToLowerInvariant()
            : $"{uri.Scheme}://{uri.Host}:{uri.Port}".ToLowerInvariant();
    }
}

/// <summary>
/// Enforces application/json Content-Type on JSON endpoints before model binding and returns 415 otherwise.
/// </summary>
public sealed class RequireJsonContentTypeFilter : IAsyncResourceFilter, IOrderedFilter
{
    public int Order => -100;

    public Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        HttpRequest request = context.HttpContext.Request;
        if (!MediaTypeMatchesJson(request.ContentType))
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            context.HttpContext.Response.Headers.Pragma = "no-cache";
            context.Result = new ObjectResult(new ApiMessageResponse(AuthConstants.Messages.UnsupportedMediaType))
            {
                StatusCode = StatusCodes.Status415UnsupportedMediaType
            };
            return Task.CompletedTask;
        }

        return next();
    }

    private static bool MediaTypeMatchesJson(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return false;
        }

        string mediaType = contentType.Split(';', 2)[0].Trim();
        return string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase);
    }
}
