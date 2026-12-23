using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using MyCompany.Api.Contracts;
using MyCompany.Api.Filters;
using MyCompany.Api.Middleware;
using MyCompany.Api.OpenApi;
using MyCompany.Api.Security;
using MyCompany.Application.Abstractions;
using MyCompany.Application.Options;
using MyCompany.Domain.Constants;
using MyCompany.Infrastructure;
using MyCompany.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

// Bind strongly typed authentication options
builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection(JwtOptions.SectionName));
builder.Services.Configure<AuthSessionOptions>(builder.Configuration.GetSection(AuthSessionOptions.SectionName));
builder.Services.Configure<LockoutOptions>(builder.Configuration.GetSection(LockoutOptions.SectionName));
builder.Services.Configure<AuthCookieOptions>(builder.Configuration.GetSection(AuthCookieOptions.SectionName));
builder.Services.Configure<AuthSecurityOptions>(builder.Configuration.GetSection(AuthSecurityOptions.SectionName));
builder.Services.Configure<AuthRateLimitOptions>(builder.Configuration.GetSection(AuthRateLimitOptions.SectionName));
builder.Services.Configure<DevSeedOptions>(builder.Configuration.GetSection(DevSeedOptions.SectionName));

builder.Services.AddInfrastructure(builder.Configuration);

builder.Services.AddScoped<AuthCookieManager>();
builder.Services.AddScoped<AuthCsrfValidationFilter>();
builder.Services.AddScoped<RequireJsonContentTypeFilter>();

builder.Services.AddControllers()
    .ConfigureApiBehaviorOptions(options =>
    {
        options.InvalidModelStateResponseFactory = context =>
        {
            context.HttpContext.Response.Headers.CacheControl = "no-store";
            context.HttpContext.Response.Headers.Pragma = "no-cache";
            return new BadRequestObjectResult(new ApiMessageResponse(AuthConstants.Messages.InvalidRequestData));
        };
    });

builder.Services.AddOpenApi("v1", options =>
{
    options.AddDocumentTransformer<AuthOpenApiDocumentTransformer>();
    options.AddOperationTransformer<AuthOpenApiOperationTransformer>();
    options.AddSchemaTransformer<AuthOpenApiSchemaTransformer>();
});

// Strict CORS allowlist (bound lazily so test host configuration overrides apply)
builder.Services.AddCors();
builder.Services.AddOptions<Microsoft.AspNetCore.Cors.Infrastructure.CorsOptions>()
    .Configure<IConfiguration>((options, config) =>
    {
        string[] allowedOrigins = config.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
        options.AddPolicy("StrictAuthCors", policy =>
        {
            if (allowedOrigins.Length > 0)
            {
                policy.WithOrigins(allowedOrigins)
                    .AllowCredentials()
                    .WithHeaders("Content-Type", AuthConstants.Headers.CsrfProtection)
                    .WithMethods("GET", "POST", "PUT", "DELETE", "OPTIONS");
            }
        });
    });

// Rate limiting for authentication endpoints
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, ct) =>
    {
        context.HttpContext.Response.Headers.CacheControl = "no-store";
        context.HttpContext.Response.Headers.Pragma = "no-cache";

        int retryAfterSeconds = 60;
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan retryAfter))
        {
            retryAfterSeconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
        }

        context.HttpContext.Response.Headers[AuthConstants.Headers.RetryAfter] =
            retryAfterSeconds.ToString(CultureInfo.InvariantCulture);

        context.HttpContext.Response.ContentType = "application/json";
        await context.HttpContext.Response.WriteAsJsonAsync(
            new ApiMessageResponse(AuthConstants.Messages.RateLimitExceeded),
            ct);
    };

    options.AddPolicy("login", httpContext =>
    {
        AuthRateLimitOptions rateOptions = httpContext.RequestServices
            .GetRequiredService<IOptions<AuthRateLimitOptions>>().Value;

        string key = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(
            key,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = rateOptions.LoginPermitLimit,
                Window = TimeSpan.FromSeconds(rateOptions.LoginWindowSeconds),
                QueueLimit = 0,
                AutoReplenishment = true
            });
    });

    options.AddPolicy("refresh", httpContext =>
    {
        AuthRateLimitOptions rateOptions = httpContext.RequestServices
            .GetRequiredService<IOptions<AuthRateLimitOptions>>().Value;

        string key = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        return RateLimitPartition.GetFixedWindowLimiter(
            key,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = rateOptions.RefreshPermitLimit,
                Window = TimeSpan.FromSeconds(rateOptions.RefreshWindowSeconds),
                QueueLimit = 0,
                AutoReplenishment = true
            });
    });
});

// JWT Bearer authentication reading exclusively from the configured HttpOnly cookie
JwtSecurityTokenHandler.DefaultMapInboundClaims = false;

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer();

builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<TimeProvider, IOptions<JwtOptions>, IOptions<AuthCookieOptions>>(
        (options, timeProvider, jwtOptsAccessor, cookieOptsAccessor) =>
        {
            JwtOptions jwt = jwtOptsAccessor.Value;
            AuthCookieOptions cookies = cookieOptsAccessor.Value;

            byte[] keyBytes = Encoding.UTF8.GetBytes(jwt.SigningKey);
            options.MapInboundClaims = false;
            options.RequireHttpsMetadata = true;
            options.SaveToken = false;

            options.TokenValidationParameters = new TokenValidationParameters
            {
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(keyBytes),
                ValidateIssuer = true,
                ValidIssuer = jwt.Issuer,
                ValidateAudience = true,
                ValidAudience = jwt.Audience,
                ValidateLifetime = true,
                ClockSkew = TimeSpan.Zero,
                ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                LifetimeValidator = (notBefore, expires, _, _) =>
                {
                    DateTime utcNow = timeProvider.GetUtcNow().UtcDateTime;
                    if (notBefore.HasValue && notBefore.Value > utcNow)
                    {
                        return false;
                    }

                    return expires.HasValue && expires.Value > utcNow;
                }
            };

            options.Events = new JwtBearerEvents
            {
                OnMessageReceived = context =>
                {
                    if (context.Request.Cookies.TryGetValue(cookies.AccessTokenCookieName, out string? token))
                    {
                        context.Token = token;
                    }
                    return Task.CompletedTask;
                },
                OnTokenValidated = async context =>
                {
                    ClaimsPrincipal? principal = context.Principal;
                    string? sub = principal?.FindFirst(AuthConstants.ClaimTypes.Subject)?.Value;
                    string? sid = principal?.FindFirst(AuthConstants.ClaimTypes.SessionId)?.Value;
                    string? sv = principal?.FindFirst(AuthConstants.ClaimTypes.SecurityVersion)?.Value;

                    if (!Guid.TryParse(sub, out Guid userId) ||
                        !Guid.TryParse(sid, out Guid sessionId) ||
                        !int.TryParse(sv, NumberStyles.Integer, CultureInfo.InvariantCulture, out int securityVersion))
                    {
                        context.Fail("Missing required session claims.");
                        return;
                    }

                    IRefreshTokenRepository refreshRepo = context.HttpContext.RequestServices
                        .GetRequiredService<IRefreshTokenRepository>();
                    TimeProvider tp = context.HttpContext.RequestServices.GetRequiredService<TimeProvider>();

                    bool active = await refreshRepo.IsSessionActiveAsync(
                        sessionId,
                        userId,
                        securityVersion,
                        tp.GetUtcNow(),
                        context.HttpContext.RequestAborted);

                    if (!active)
                    {
                        context.Fail("Session is revoked, expired, or account is ineligible.");
                    }
                },
                OnChallenge = async context =>
                {
                    context.HandleResponse();
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    context.Response.Headers.CacheControl = "no-store";
                    context.Response.ContentType = "application/json";
                    await context.Response.WriteAsJsonAsync(
                        new ApiMessageResponse(AuthConstants.Messages.SessionExpired));
                }
            };
        });

builder.Services.AddAuthorization();

var app = builder.Build();

app.UseMiddleware<GlobalExceptionMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/openapi/v1.json", "MyCompany API v1");
    });

    await using AsyncServiceScope seedScope = app.Services.CreateAsyncScope();
    IDevelopmentUserSeeder developmentUserSeeder = seedScope.ServiceProvider.GetRequiredService<IDevelopmentUserSeeder>();
    await developmentUserSeeder.SeedAsync(app.Lifetime.ApplicationStopping);
}

app.UseMiddleware<AuthRequestGuardMiddleware>();
app.UseCors("StrictAuthCors");
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();

public partial class Program;
