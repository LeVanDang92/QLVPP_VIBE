using System.Net;
using System.Net.Http.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using OfficeSupply.Application.Identity;
using OfficeSupply.Contracts.Auth;
using OfficeSupply.Infrastructure.Email;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;

namespace OfficeSupply.Api.IntegrationTests;

[Collection("Identity SQL database")]
public sealed class AccountRecoveryTests
{
    [Fact]
    public async Task ForgotPassword_WhenDeliveryIsDisabled_ReturnsServiceUnavailable()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<EmailConfiguration>();
                services.AddSingleton(new EmailConfiguration());
            }));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost")
        });
        var ct = TestContext.Current.CancellationToken;
        var xsrf = await GetXsrfAsync(client, ct);

        await AssertPostAsync(client, "forgot-password", new ForgotPasswordRequest("user@example.test"), xsrf,
            HttpStatusCode.ServiceUnavailable, ct);
    }

    [Fact]
    public async Task Recovery_ConfirmsEmailBeforeResetAndRejectsUsedTokens()
    {
        var testConnection = Environment.GetEnvironmentVariable("QLVPP_SQL_TEST_CONNECTION_STRING");
        Assert.SkipUnless(!string.IsNullOrWhiteSpace(testConnection), "Requires the dedicated SQL test database.");
        Assert.Equal("VPP_VIBE_TEST_DB", new SqlConnectionStringBuilder(testConnection).InitialCatalog);
        using var setup = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = testConnection })));
        await using var scope = setup.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OfficeSupplyDbContext>();
        Assert.Equal("VPP_VIBE_TEST_DB", db.Database.GetDbConnection().Database);
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var ct = TestContext.Current.CancellationToken;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var name = $"recovery-test-{Guid.NewGuid():N}";
        var email = $"{name}@example.test";
        var user = new ApplicationUser { UserName = name, Email = email, CreatedAt = DateTimeOffset.UtcNow };
        var initial = Guid.NewGuid().ToString("N");
        var replacement = Guid.NewGuid().ToString("N");
        var mail = new CapturingEmailSender();
        Assert.True((await users.CreateAsync(user, initial)).Succeeded);
        using var factory = setup.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<OfficeSupplyDbContext>();
            services.AddSingleton(db);
            services.RemoveAll<IAccountEmailSender>();
            services.AddSingleton<IAccountEmailSender>(mail);
            services.RemoveAll<EmailConfiguration>();
            services.AddSingleton(new EmailConfiguration
            {
                EnableDelivery = true,
                PublicBaseUrl = "https://qlvpp.example.test/intranet/"
            });
        }));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });
        var xsrf = await GetXsrfAsync(client, ct);

        await AssertPostAsync(client, "forgot-password", new ForgotPasswordRequest("unknown@example.test"), xsrf,
            HttpStatusCode.NoContent, ct);
        await AssertPostAsync(client, "forgot-password", new ForgotPasswordRequest(email), xsrf,
            HttpStatusCode.NoContent, ct);
        var confirmation = await ReadTokenAsync(mail, user, "/intranet/confirm-email", ct);
        await AssertPostAsync(client, "reset-password", new ResetPasswordRequest(user.Id, confirmation, replacement), xsrf,
            HttpStatusCode.BadRequest, ct);
        await AssertPostAsync(client, "confirm-email", new ConfirmEmailRequest(user.Id, confirmation), xsrf,
            HttpStatusCode.NoContent, ct);
        await AssertPostAsync(client, "confirm-email", new ConfirmEmailRequest(user.Id, confirmation), xsrf,
            HttpStatusCode.BadRequest, ct);

        await AssertPostAsync(client, "forgot-password", new ForgotPasswordRequest(email), xsrf,
            HttpStatusCode.NoContent, ct);
        var reset = await ReadTokenAsync(mail, user, "/intranet/reset-password", ct);
        var options = factory.Services.GetRequiredService<IOptions<DataProtectionTokenProviderOptions>>().Value;
        Assert.Equal(TimeSpan.FromHours(1), options.TokenLifespan);
        try
        {
            options.TokenLifespan = TimeSpan.FromTicks(1);
            await AssertPostAsync(client, "reset-password", new ResetPasswordRequest(user.Id, reset, replacement), xsrf,
                HttpStatusCode.BadRequest, ct);
        }
        finally
        {
            options.TokenLifespan = TimeSpan.FromHours(1);
        }

        var sessionStore = scope.ServiceProvider.GetRequiredService<UserSessionStore>();
        var session = await sessionStore.CreateAsync(user, ct);
        await AssertPostAsync(client, "reset-password", new ResetPasswordRequest(user.Id, reset, replacement), xsrf,
            HttpStatusCode.NoContent, ct);
        await AssertPostAsync(client, "reset-password", new ResetPasswordRequest(user.Id, reset, initial), xsrf,
            HttpStatusCode.BadRequest, ct);
        Assert.False(await sessionStore.ValidateAndTouchAsync(user.Id, session, ct));
        Assert.True(await users.CheckPasswordAsync(user, replacement));
        Assert.False(mail.Messages.Reader.TryRead(out _));
        await transaction.RollbackAsync(ct);
    }

    private static async Task<string> GetXsrfAsync(HttpClient client, CancellationToken cancellationToken)
    {
        using var response = await client.GetAsync("/api/v1/auth/csrf", cancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var token = Assert.Single(response.Headers.GetValues("Set-Cookie")
            .Select(value => SetCookieHeaderValue.Parse(value)), cookie => cookie.Name == "XSRF-TOKEN");
        return Assert.IsType<string>(token.Value.Value);
    }

    private static async Task AssertPostAsync<T>(HttpClient client, string route, T body, string xsrf,
        HttpStatusCode expected, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/auth/{route}")
        {
            Content = JsonContent.Create(body)
        };
        request.Headers.Add("X-XSRF-TOKEN", xsrf);
        using var response = await client.SendAsync(request, ct);
        Assert.Equal(expected, response.StatusCode);
    }

    private static async Task<string> ReadTokenAsync(CapturingEmailSender sender, ApplicationUser user, string path,
        CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        var message = await sender.Messages.Reader.ReadAsync(timeout.Token);
        Assert.Equal(user.Email, message.Recipient);
        var link = new Uri(message.Body.Split('\n')[^1]);
        Assert.Equal("qlvpp.example.test", link.Host);
        Assert.Equal(path, link.AbsolutePath);
        Assert.Empty(link.Query);
        var parameters = QueryHelpers.ParseQuery(link.Fragment.TrimStart('#'));
        Assert.Equal(user.Id.ToString(), parameters["userId"].ToString());
        return Assert.IsType<string>(parameters["token"].FirstOrDefault());
    }

    private sealed class CapturingEmailSender : IAccountEmailSender
    {
        public Channel<(string Recipient, string Body)> Messages { get; } = Channel.CreateUnbounded<(string, string)>();

        public async Task SendAsync(string recipient, string subject, string body, CancellationToken cancellationToken)
        {
            await Messages.Writer.WriteAsync((recipient, body), cancellationToken);
        }
    }
}
