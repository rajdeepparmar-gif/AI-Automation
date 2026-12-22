using System.Net;
using System.Text.Json;
using MyCompany.Domain.Constants;
using MyCompany.IntegrationTests.TestInfrastructure;

namespace MyCompany.IntegrationTests;

public sealed class SwaggerAndOpenApiIntegrationTests
{
    [Fact]
    public async Task Development_ExposesSwaggerUiAndOpenApiWithLoginParamsAndWithoutLoginCsrfHeader()
    {
        await using var factory = new AuthWebApplicationFactory();
        await factory.InitializeAsync();
        using HttpClient client = factory.CreateHttpsClient();

        using HttpResponseMessage swaggerResp = await client.GetAsync("/swagger/index.html");
        Assert.Equal(HttpStatusCode.OK, swaggerResp.StatusCode);
        string swaggerHtml = await swaggerResp.Content.ReadAsStringAsync();
        Assert.Contains("Swagger UI", swaggerHtml, StringComparison.OrdinalIgnoreCase);

        using HttpResponseMessage openApiResp = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, openApiResp.StatusCode);
        using JsonDocument doc = JsonDocument.Parse(await openApiResp.Content.ReadAsStringAsync());

        JsonElement info = doc.RootElement.GetProperty("info");
        Assert.Equal("MyCompany API", info.GetProperty("title").GetString());
        Assert.Equal("v1", info.GetProperty("version").GetString());

        JsonElement securitySchemes = doc.RootElement.GetProperty("components").GetProperty("securitySchemes");
        Assert.True(securitySchemes.TryGetProperty("Bearer", out _));

        JsonElement loginOp = doc.RootElement
            .GetProperty("paths")
            .GetProperty("/api/v1/auth/login")
            .GetProperty("post");

        Assert.True(loginOp.GetProperty("responses").TryGetProperty("200", out _));
        Assert.False(loginOp.TryGetProperty("security", out _));
        Assert.False(loginOp.TryGetProperty("parameters", out _));

        JsonElement loginRequestSchemaRef = loginOp
            .GetProperty("requestBody")
            .GetProperty("content")
            .GetProperty("application/json")
            .GetProperty("schema");
        Assert.Equal("#/components/schemas/LoginRequest", loginRequestSchemaRef.GetProperty("$ref").GetString());

        JsonElement loginSchema = doc.RootElement
            .GetProperty("components")
            .GetProperty("schemas")
            .GetProperty("LoginRequest");
        Assert.Equal("object", loginSchema.GetProperty("type").GetString());

        JsonElement properties = loginSchema.GetProperty("properties");
        Assert.Equal("string", properties.GetProperty("identifier").GetProperty("type").GetString());
        Assert.Equal("string", properties.GetProperty("password").GetProperty("type").GetString());
        Assert.Equal("password", properties.GetProperty("password").GetProperty("format").GetString());
        Assert.Equal("boolean", properties.GetProperty("rememberMe").GetProperty("type").GetString());
        Assert.False(properties.GetProperty("rememberMe").GetProperty("default").GetBoolean());

        string[] requiredFields = loginSchema.GetProperty("required")
            .EnumerateArray()
            .Select(e => e.GetString()!)
            .ToArray();
        Assert.Contains("identifier", requiredFields);
        Assert.Contains("password", requiredFields);

        JsonElement refreshOp = doc.RootElement
            .GetProperty("paths")
            .GetProperty("/api/v1/auth/refresh")
            .GetProperty("post");

        Assert.True(refreshOp.GetProperty("responses").TryGetProperty("200", out _));
        Assert.False(refreshOp.TryGetProperty("security", out _));
        string[] refreshHeaders = refreshOp.GetProperty("parameters")
            .EnumerateArray()
            .Select(p => p.GetProperty("name").GetString()!)
            .ToArray();
        Assert.Contains(AuthConstants.Headers.CsrfProtection, refreshHeaders);

        JsonElement protectedOp = doc.RootElement
            .GetProperty("paths")
            .GetProperty("/api/test/protected")
            .GetProperty("get");
        Assert.True(protectedOp.TryGetProperty("security", out JsonElement protectedSecurity));
        Assert.True(protectedSecurity.GetArrayLength() > 0);
    }

    [Fact]
    public async Task Production_DoesNotExposeSwaggerUiOrOpenApiDocument()
    {
        await using var factory = new AuthWebApplicationFactory(environment: "Production");
        await factory.InitializeAsync();
        using HttpClient client = factory.CreateHttpsClient();

        using HttpResponseMessage openApiResp = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.NotFound, openApiResp.StatusCode);

        using HttpResponseMessage swaggerResp = await client.GetAsync("/swagger/index.html");
        Assert.Equal(HttpStatusCode.NotFound, swaggerResp.StatusCode);
    }
}
