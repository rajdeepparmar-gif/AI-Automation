using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using MyCompany.Domain.Constants;
using MyCompany.IntegrationTests.TestInfrastructure;

namespace MyCompany.IntegrationTests;

public sealed class SwaggerAndOpenApiIntegrationTests(AuthWebApplicationFactory factory)
    : IClassFixture<AuthWebApplicationFactory>
{
    [Fact]
    public async Task GetOpenApiDocument_InDevelopment_Returns200WithMetadataSchemesAndOperations()
    {
        using HttpClient client = factory.CreateHttpsClient();

        using HttpResponseMessage response = await client.GetAsync("/openapi/v1.json");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);

        string json = await response.Content.ReadAsStringAsync();
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        JsonElement info = root.GetProperty("info");
        Assert.Equal("MyCompany API", info.GetProperty("title").GetString());
        Assert.Equal("v1", info.GetProperty("version").GetString());
        Assert.False(string.IsNullOrWhiteSpace(info.GetProperty("description").GetString()));

        JsonElement securitySchemes = root.GetProperty("components").GetProperty("securitySchemes");
        Assert.True(securitySchemes.TryGetProperty("Bearer", out JsonElement bearerScheme));
        Assert.Equal("http", bearerScheme.GetProperty("type").GetString());
        Assert.Equal("bearer", bearerScheme.GetProperty("scheme").GetString());

        JsonElement paths = root.GetProperty("paths");
        Assert.True(paths.TryGetProperty("/api/v1/auth/login", out JsonElement loginPath));
        Assert.True(paths.TryGetProperty("/api/v1/auth/refresh", out JsonElement refreshPath));

        JsonElement loginPost = loginPath.GetProperty("post");
        Assert.False(loginPost.TryGetProperty("security", out _));
        Assert.True(loginPost.GetProperty("responses").TryGetProperty("200", out _));
        Assert.False(
            HasHeaderParameter(loginPost, AuthConstants.Headers.CsrfProtection),
            "Login is exempt from the CSRF header requirement under Issue #68.");
        Assert.True(loginPost.GetProperty("requestBody").GetProperty("content").TryGetProperty("application/json", out _));

        JsonElement schemas = root.GetProperty("components").GetProperty("schemas");
        Assert.True(schemas.TryGetProperty("LoginRequest", out JsonElement loginRequestSchema));
        JsonElement loginProps = loginRequestSchema.GetProperty("properties");
        Assert.True(loginProps.TryGetProperty("identifier", out _));
        Assert.True(loginProps.TryGetProperty("password", out _));
        Assert.True(loginProps.TryGetProperty("rememberMe", out _));

        JsonElement refreshPost = refreshPath.GetProperty("post");
        Assert.False(refreshPost.TryGetProperty("security", out _));
        Assert.True(refreshPost.GetProperty("responses").TryGetProperty("200", out _));
        Assert.True(HasHeaderParameter(refreshPost, AuthConstants.Headers.CsrfProtection));

        foreach (JsonProperty pathItem in paths.EnumerateObject())
        {
            foreach (JsonProperty operation in pathItem.Value.EnumerateObject())
            {
                if (operation.Value.ValueKind != JsonValueKind.Object ||
                    !operation.Value.TryGetProperty("responses", out JsonElement responses))
                {
                    continue;
                }

                bool hasSuccessResponse = responses.EnumerateObject()
                    .Any(r => r.Name.StartsWith("2", StringComparison.Ordinal));
                Assert.True(hasSuccessResponse, $"Operation {operation.Name} on {pathItem.Name} lacks a 2xx response.");
            }
        }
    }

    [Fact]
    public async Task GetSwaggerUi_InDevelopment_Returns200BoundToOpenApiV1Json()
    {
        using HttpClient client = factory.CreateHttpsClient();

        using HttpResponseMessage redirectResponse = await client.GetAsync("/swagger");
        Assert.True(
            redirectResponse.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.OK,
            $"Expected 301 or 200 for /swagger, got {redirectResponse.StatusCode}.");

        using HttpResponseMessage uiResponse = await client.GetAsync("/swagger/index.html");
        Assert.Equal(HttpStatusCode.OK, uiResponse.StatusCode);
        Assert.Equal("text/html", uiResponse.Content.Headers.ContentType?.MediaType);

        string html = await uiResponse.Content.ReadAsStringAsync();
        Assert.Contains("index.js", html, StringComparison.Ordinal);

        using HttpResponseMessage indexJsResponse = await client.GetAsync("/swagger/index.js");
        Assert.Equal(HttpStatusCode.OK, indexJsResponse.StatusCode);
        string indexJs = await indexJsResponse.Content.ReadAsStringAsync();
        Assert.Contains("/openapi/v1.json", indexJs, StringComparison.Ordinal);
        Assert.Contains("MyCompany API v1", indexJs, StringComparison.Ordinal);

        using HttpResponseMessage scriptResponse = await client.GetAsync("/swagger/swagger-ui-bundle.js");
        Assert.Equal(HttpStatusCode.OK, scriptResponse.StatusCode);
    }

    [Fact]
    public async Task GetSwaggerAndOpenApi_InProduction_Returns404()
    {
        await using var prodFactory = new ProductionHostWebApplicationFactory();
        using HttpClient client = prodFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost:7251"),
            AllowAutoRedirect = false
        });

        using HttpResponseMessage openApiResponse = await client.GetAsync("/openapi/v1.json");
        using HttpResponseMessage swaggerResponse = await client.GetAsync("/swagger");
        using HttpResponseMessage swaggerIndexResponse = await client.GetAsync("/swagger/index.html");

        Assert.Equal(HttpStatusCode.NotFound, openApiResponse.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, swaggerResponse.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, swaggerIndexResponse.StatusCode);
    }

    [Fact]
    public async Task Login_FromDevelopmentLaunchOrigin_PassesCsrfValidation()
    {
        string dbName = $"MyCompanyDevCors_{Guid.NewGuid():N}";
        string connectionString =
            $"Server=(localdb)\\MSSQLLocalDB;Database={dbName};Trusted_Connection=True;MultipleActiveResultSets=True;TrustServerCertificate=True";

        try
        {
            await using var devConfigFactory = new DevelopmentDefaultsWebApplicationFactory(connectionString);
            using HttpClient client = devConfigFactory.CreateClient(new WebApplicationFactoryClientOptions
            {
                BaseAddress = new Uri("https://localhost:7251"),
                AllowAutoRedirect = false,
                HandleCookies = false
            });

            using HttpResponseMessage response = await client.SendAsync(
                HttpTestHelpers.CreateLoginRequest(
                    new { identifier = "swagger.tester", password = "SwaggerPass!2026" },
                    origin: "https://localhost:7251"));

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        finally
        {
            await DropDatabaseIfExistsAsync(dbName);
        }
    }

    private static async Task DropDatabaseIfExistsAsync(string dbName)
    {
        try
        {
            await using var conn = new Microsoft.Data.SqlClient.SqlConnection(
                "Server=(localdb)\\MSSQLLocalDB;Database=master;Trusted_Connection=True;TrustServerCertificate=True");
            await conn.OpenAsync();
            await using Microsoft.Data.SqlClient.SqlCommand cmd = conn.CreateCommand();
            cmd.CommandText = $"""
                IF DB_ID(N'{dbName}') IS NOT NULL
                BEGIN
                    ALTER DATABASE [{dbName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    DROP DATABASE [{dbName}];
                END
                """;
            await cmd.ExecuteNonQueryAsync();
        }
        catch
        {
            // Ignore cleanup errors on dispose
        }
    }

    private static bool HasHeaderParameter(JsonElement operation, string headerName)
    {
        if (!operation.TryGetProperty("parameters", out JsonElement parameters))
        {
            return false;
        }

        return parameters.EnumerateArray().Any(p =>
            string.Equals(p.GetProperty("name").GetString(), headerName, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(p.GetProperty("in").GetString(), "header", StringComparison.OrdinalIgnoreCase));
    }

    private sealed class ProductionHostWebApplicationFactory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Production");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] =
                        $"Server=(localdb)\\MSSQLLocalDB;Database=MyCompanyProdHost_{Guid.NewGuid():N};Trusted_Connection=True;TrustServerCertificate=True",
                    ["Jwt:SigningKey"] = AuthWebApplicationFactory.TestSigningKey,
                    ["DevSeed:Username"] = "prod.blocked",
                    ["DevSeed:Email"] = "prod.blocked@mycompany.test",
                    ["DevSeed:Password"] = "ProdBlocked!2026"
                });
            });
        }
    }

    private sealed class DevelopmentDefaultsWebApplicationFactory(string connectionString) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = connectionString,
                    ["Jwt:SigningKey"] = AuthWebApplicationFactory.TestSigningKey,
                    ["DevSeed:Username"] = "swagger.tester",
                    ["DevSeed:Email"] = "swagger.tester@mycompany.test",
                    ["DevSeed:Password"] = "SwaggerPass!2026"
                });
            });
        }
    }
}
