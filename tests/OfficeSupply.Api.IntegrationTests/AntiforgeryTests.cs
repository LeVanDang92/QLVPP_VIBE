using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;

namespace OfficeSupply.Api.IntegrationTests;

public sealed class AntiforgeryTests
{
    private const string CsrfEndpoint = "/api/v1/auth/csrf";
    private const string ProbeEndpoint = "/api/v1/test/antiforgery";

    [Fact]
    public async Task Issue_AnonymousRequest_ReturnsSecureNonCacheableCookies()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = CreateClient(factory);
        using var response = await client.GetAsync(CsrfEndpoint, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.True(response.Headers.CacheControl?.NoCache);
        var cookies = ReadCookies(response);
        var serverCookie = Assert.Single(cookies, cookie => cookie.Name == "__Host-qlvpp-antiforgery");
        var requestCookie = Assert.Single(cookies, cookie => cookie.Name == "XSRF-TOKEN");

        Assert.All(cookies, cookie =>
        {
            Assert.True(cookie.Secure);
            Assert.Equal("/", cookie.Path.Value);
            Assert.False(cookie.Domain.HasValue);
            Assert.Equal(SameSiteMode.Lax, cookie.SameSite);
            Assert.False(string.IsNullOrWhiteSpace(cookie.Value.Value));
        });
        Assert.True(serverCookie.HttpOnly);
        Assert.False(requestCookie.HttpOnly);
    }

    [Theory]
    [InlineData("POST", null, false, false)]
    [InlineData("POST", "invalid", false, false)]
    [InlineData("POST", "issued", true, false)]
    [InlineData("POST", "issued", false, true)]
    [InlineData("PUT", null, false, false)]
    [InlineData("PATCH", null, false, false)]
    [InlineData("DELETE", null, false, false)]
    public async Task Mutation_AntiforgeryToken_RequiresValidHeader(
        string method, string? header, bool expectedValid, bool formOnly)
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
                services.AddControllers().AddApplicationPart(typeof(AntiforgeryProbeController).Assembly)));
        using var client = CreateClient(factory);
        var cancellationToken = TestContext.Current.CancellationToken;
        using var tokenResponse = await client.GetAsync(CsrfEndpoint, cancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, tokenResponse.StatusCode);
        var tokenCookie = Assert.Single(ReadCookies(tokenResponse), cookie => cookie.Name == "XSRF-TOKEN");
        var token = Assert.IsType<string>(tokenCookie.Value.Value);
        using var request = new HttpRequestMessage(new HttpMethod(method), ProbeEndpoint);

        if (formOnly)
        {
            request.Content = new FormUrlEncodedContent(
                new Dictionary<string, string> { ["__RequestVerificationToken"] = token });
        }
        else if (header is not null)
        {
            request.Headers.Add("X-XSRF-TOKEN", header == "issued" ? token : header);
        }

        using var response = await client.SendAsync(request, cancellationToken);
        if (expectedValid)
        {
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            return;
        }

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        await using var content = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(content, cancellationToken: cancellationToken);
        Assert.Equal("CSRF_INVALID", document.RootElement.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(document.RootElement.GetProperty("traceId").GetString()));
    }

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory)
    {
        return factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
    }

    private static SetCookieHeaderValue[] ReadCookies(HttpResponseMessage response)
    {
        return response.Headers.GetValues("Set-Cookie").Select(value => SetCookieHeaderValue.Parse(value)).ToArray();
    }
}
