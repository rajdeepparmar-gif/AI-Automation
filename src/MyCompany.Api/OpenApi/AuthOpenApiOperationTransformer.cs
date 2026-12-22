using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using MyCompany.Api.Filters;
using MyCompany.Domain.Constants;

namespace MyCompany.Api.OpenApi;

internal sealed class AuthOpenApiOperationTransformer : IOpenApiOperationTransformer
{
    #region Public Methods

    public Task TransformAsync(
        OpenApiOperation operation,
        OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        IList<object> metadata = context.Description.ActionDescriptor.EndpointMetadata;

        bool hasAllowAnonymous = metadata.OfType<IAllowAnonymous>().Any();
        bool hasAuthorize = metadata.OfType<IAuthorizeData>().Any();

        if (!hasAllowAnonymous && hasAuthorize)
        {
            operation.Security ??= [];
            operation.Security.Add(new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference(AuthOpenApiDocumentTransformer.BearerSchemeId, context.Document)] = []
            });
        }

        if (RequiresCsrfHeader(metadata))
        {
            operation.Parameters ??= [];
            bool alreadyPresent = operation.Parameters.Any(p =>
                string.Equals(p.Name, AuthConstants.Headers.CsrfProtection, StringComparison.OrdinalIgnoreCase));

            if (!alreadyPresent)
            {
                operation.Parameters.Add(new OpenApiParameter
                {
                    Name = AuthConstants.Headers.CsrfProtection,
                    In = ParameterLocation.Header,
                    Required = true,
                    Description = "Non-empty anti-CSRF header required alongside an allowlisted Origin or Referer.",
                    Schema = new OpenApiSchema
                    {
                        Type = JsonSchemaType.String
                    }
                });
            }
        }

        return Task.CompletedTask;
    }

    #endregion

    #region Private Helpers

    private static bool RequiresCsrfHeader(IList<object> metadata) =>
        metadata.OfType<AuthCsrfValidationFilter>().Any() ||
        metadata.OfType<ServiceFilterAttribute>().Any(f => f.ServiceType == typeof(AuthCsrfValidationFilter));

    #endregion
}
