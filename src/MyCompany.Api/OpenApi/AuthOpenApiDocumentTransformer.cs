using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace MyCompany.Api.OpenApi;

internal sealed class AuthOpenApiDocumentTransformer : IOpenApiDocumentTransformer
{
    public const string BearerSchemeId = "Bearer";

    public Task TransformAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        document.Info.Title = "MyCompany API";
        document.Info.Version = "v1";
        document.Info.Description = "Authentication and session management API for MyCompany.";

        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>(StringComparer.Ordinal);
        document.Components.SecuritySchemes[BearerSchemeId] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            Description = "JWT access token issued in the MyCompany.AccessToken HttpOnly cookie."
        };

        return Task.CompletedTask;
    }
}
