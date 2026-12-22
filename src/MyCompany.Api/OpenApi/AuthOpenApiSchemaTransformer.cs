using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using MyCompany.Api.Contracts;

namespace MyCompany.Api.OpenApi;

internal sealed class AuthOpenApiSchemaTransformer : IOpenApiSchemaTransformer
{
    public Task TransformAsync(
        OpenApiSchema schema,
        OpenApiSchemaTransformerContext context,
        CancellationToken cancellationToken)
    {
        if (context.JsonTypeInfo.Type != typeof(LoginRequest))
        {
            return Task.CompletedTask;
        }

        schema.Type = JsonSchemaType.Object;
        schema.Properties ??= new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal);

        var identifierSchema = new OpenApiSchema
        {
            Type = JsonSchemaType.String,
            Description = "Username (3-50 characters) or email address."
        };
        if (JsonValue.Create("alex.morgan") is JsonNode identifierExample)
        {
            identifierSchema.Examples = [identifierExample];
        }

        schema.Properties["identifier"] = identifierSchema;
        schema.Properties["password"] = new OpenApiSchema
        {
            Type = JsonSchemaType.String,
            Format = "password",
            Description = "Account password (up to 128 Unicode code points)."
        };
        schema.Properties["rememberMe"] = new OpenApiSchema
        {
            Type = JsonSchemaType.Boolean,
            Description = "Whether to issue a persistent 30-day refresh session.",
            Default = JsonValue.Create(false)
        };
        schema.Required ??= new HashSet<string>(StringComparer.Ordinal);
        schema.Required.Add("identifier");
        schema.Required.Add("password");

        return Task.CompletedTask;
    }
}
