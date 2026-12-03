using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace OfficeSupply.Api.IntegrationTests;

public sealed class ApiFoundationTests
{
    [Fact]
    public async Task Health_WithoutConnectionString_LivenessSucceedsAndReadinessFails()
    {
        using var factory = CreateFactory("Development");
        using var client = CreateClient(factory);

        using var live = await client.GetAsync("/health/live", TestContext.Current.CancellationToken);
        using var ready = await client.GetAsync("/health/ready", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
    }

    [Theory]
    [InlineData("Development", HttpStatusCode.OK)]
    [InlineData("Production", HttpStatusCode.NotFound)]
    public async Task OpenApi_ByEnvironment_ExposesDocumentOnlyInDevelopment(
        string environment,
        HttpStatusCode expectedStatus)
    {
        using var factory = CreateFactory(environment);
        using var client = CreateClient(factory);

        using var response = await client.GetAsync("/openapi/v1.json", TestContext.Current.CancellationToken);

        Assert.Equal(expectedStatus, response.StatusCode);
        if (expectedStatus == HttpStatusCode.OK)
        {
            await using var content = await response.Content.ReadAsStreamAsync(TestContext.Current.CancellationToken);
            using var document = await JsonDocument.ParseAsync(content, cancellationToken: TestContext.Current.CancellationToken);
            Assert.True(document.RootElement.TryGetProperty("openapi", out _));
        }
    }

    [Fact]
    public async Task OpenApi_DeclaresActualSuccessResponsesAndRequiredMutationHeaders()
    {
        using var factory = CreateFactory("Development");
        using var client = CreateClient(factory);
        var token = TestContext.Current.CancellationToken;
        using var response = await client.GetAsync("/openapi/v1.json", token);
        response.EnsureSuccessStatusCode();
        await using var content = await response.Content.ReadAsStreamAsync(token);
        using var document = await JsonDocument.ParseAsync(content, cancellationToken: token);
        var paths = document.RootElement.GetProperty("paths");
        Assert.DoesNotContain(paths.EnumerateObject(), path => path.Name.Contains("outbox", StringComparison.OrdinalIgnoreCase));

        foreach (var directory in new[] { "users", "roles", "departments", "employees", "categories", "units", "products", "suppliers", "warehouses", "requisitions" })
        {
            var path = $"/api/v1/{directory}";
            Assert.True(paths.GetProperty(path).TryGetProperty("get", out _));
            CheckOperation(path, "post", "201", "X-XSRF-TOKEN", "Idempotency-Key");
            CheckOperation(path + "/{id}", "put", "200", "X-XSRF-TOKEN", "If-Match");
        }

        CheckOperation("/api/v1/users/{id}/warehouses", "post", "200", "X-XSRF-TOKEN", "If-Match", "Idempotency-Key");
        CheckOperation("/api/v1/warehouses/{id}/deactivate", "post", "200", "X-XSRF-TOKEN", "If-Match", "Idempotency-Key");
        CheckOperation("/api/v1/departments/{id}/managers", "put", "200", "X-XSRF-TOKEN", "If-Match");
        CheckOperation("/api/v1/order-cycles", "post", "201", "X-XSRF-TOKEN", "Idempotency-Key");
        CheckOperation("/api/v1/order-cycles/{id}", "put", "200", "X-XSRF-TOKEN", "If-Match");
        CheckOperation("/api/v1/requisitions/{id}", "get", "200");
        var workflowPaths = new[] { "approve", "cancel", "edit-returned", "reject", "return", "submit" }.Select(action => $"/api/v1/requisitions/{{id}}/{action}").ToArray();
        foreach (var path in workflowPaths)
            CheckOperation(path, "post", "200", "X-XSRF-TOKEN", "Idempotency-Key", "If-Match");
        Assert.Equal(workflowPaths, paths.EnumerateObject().Select(path => path.Name)
            .Where(path => path.StartsWith("/api/v1/requisitions/{id}/", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        foreach (var action in new[] { "open", "close", "reopen", "extend-deadline" })
        {
            CheckOperation($"/api/v1/order-cycles/{{id}}/{action}", "post", "200", "X-XSRF-TOKEN", "Idempotency-Key", "If-Match");
        }
        CheckOperation("/api/v1/auth/csrf", "get", "204");
        foreach (var action in new[] { "login", "logout", "change-password", "forgot-password", "confirm-email", "reset-password" })
        {
            CheckOperation("/api/v1/auth/" + action, "post", "204", "X-XSRF-TOKEN");
        }

        Assert.True(paths.GetProperty("/api/v1/users/{id}/warehouse-options").TryGetProperty("get", out _));
        Assert.True(paths.GetProperty("/api/v1/permissions").TryGetProperty("get", out _));
        Assert.True(paths.GetProperty("/api/v1/audit-logs").TryGetProperty("get", out _));

        void CheckOperation(string path, string method, string status, params string[] headers)
        {
            var operation = paths.GetProperty(path).GetProperty(method);
            Assert.True(operation.GetProperty("responses").TryGetProperty(status, out _), $"{method} {path} should describe {status}.");
            var required = operation.TryGetProperty("parameters", out var parameters)
                ? parameters.EnumerateArray().Where(parameter => parameter.GetProperty("in").GetString() == "header" &&
                    parameter.GetProperty("required").GetBoolean()).Select(parameter => parameter.GetProperty("name").GetString()).Order().ToArray()
                : [];
            Assert.Equal(headers.Order(), required);
        }
    }

    [Theory]
    [InlineData("Development", "/health/live", HttpStatusCode.OK)]
    [InlineData("Production", "/api/v1/unknown", HttpStatusCode.NotFound)]
    public async Task Responses_ByEnvironment_ApplySecurityHeaders(string environment, string path, HttpStatusCode status)
    {
        using var factory = CreateFactory(environment);
        using var client = CreateClient(factory, new Uri("https://qlvpp.example.test"));

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        Assert.Equal(status, response.StatusCode);
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("no-referrer", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
        var contentSecurityPolicy = Assert.Single(response.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains("default-src 'none'", contentSecurityPolicy);
        Assert.Contains("frame-ancestors 'none'", contentSecurityPolicy);
        Assert.Equal(environment == "Production", response.Headers.Contains("Strict-Transport-Security"));
    }

    [Fact]
    public async Task Health_WhenCompatibleSqlServerIsAvailable_ReadinessSucceeds()
    {
        var connectionString = Environment.GetEnvironmentVariable("QLVPP_SQL_TEST_CONNECTION_STRING");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(connectionString),
            "Set QLVPP_SQL_TEST_CONNECTION_STRING to an authorized test database with SQL compatibility level 130 or higher.");
        var cancellationToken = TestContext.Current.CancellationToken;
        using var factory = CreateFactory("Development", connectionString);
        using var client = CreateClient(factory);

        using var response = await client.GetAsync("/health/ready", cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static WebApplicationFactory<Program> CreateFactory(string environment, string connectionString = "")
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(webHost =>
        {
            webHost.UseEnvironment(environment);
            webHost.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = connectionString }));
        });
    }

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory, Uri? baseAddress = null)
    {
        return factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = baseAddress ?? new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
    }
}
