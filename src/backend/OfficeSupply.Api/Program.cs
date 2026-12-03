using System.Diagnostics;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.OpenApi;
using OfficeSupply.Api.Security;
using OfficeSupply.Application;
using OfficeSupply.Application.Features.Administration;
using OfficeSupply.Application.Features.Categories;
using OfficeSupply.Application.Features.OrderCycles;
using OfficeSupply.Application.Features.PurchaseOrders;
using OfficeSupply.Application.Features.Quotations;
using OfficeSupply.Application.Features.Requisitions;
using OfficeSupply.Application.Features.SupplierPrices;
using OfficeSupply.Application.Features.Suppliers;
using OfficeSupply.Domain.Authorization;
using OfficeSupply.Infrastructure;
using OfficeSupply.Infrastructure.Email;
using OfficeSupply.Persistence;
using OfficeSupply.Persistence.Identity;
using OpenTelemetry.Trace;
using Serilog;

var provisionAdministrator = args.Length > 0 && args[0] == "provision-admin";
var builder = WebApplication.CreateBuilder(provisionAdministrator ? [] : args);

builder.Services.AddApplication();
builder.Services.AddPersistence();
builder.Services.AddInfrastructure();
builder.Services.AddSingleton(builder.Configuration.GetSection("EmailConfiguration").Get<EmailConfiguration>() ?? new());
builder.Services.AddMemoryCache();
builder.Services.AddScoped<AccountRecovery>();
builder.Services.AddSingleton<AccountRecoveryQueue>();
builder.Services.AddHostedService(services => services.GetRequiredService<AccountRecoveryQueue>());
builder.Services.AddScoped<SessionAuthentication>();
builder.Services.AddScoped<AccountAudit>();
builder.Services.AddScoped<IAuthorizationHandler, AdministrationPermissionHandler>();
builder.Services.AddSingleton<IAdministrationPasswordFingerprint, AdministrationPasswordFingerprint>();
builder.Services.AddScoped<IssueAntiforgeryToken>();
builder.Services.AddAuthentication(IdentityConstants.ApplicationScheme)
    .AddCookie(IdentityConstants.ApplicationScheme, options =>
    {
        options.Cookie.Name = "__Host-qlvpp-session";
        options.Cookie.Path = "/";
        options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.ExpireTimeSpan = UserSessionStore.AbsoluteLifetime;
        options.SlidingExpiration = false;
        options.Events.OnValidatePrincipal = async context =>
        {
            var sessions = context.HttpContext.RequestServices.GetRequiredService<UserSessionStore>();
            if (!SessionAuthentication.TryGetSession(context.Principal, out var userId, out var sessionId) ||
                !await sessions.ValidateAndTouchAsync(userId, sessionId, context.HttpContext.RequestAborted))
            {
                context.RejectPrincipal();
            }
        };
        options.Events.OnRedirectToLogin = context =>
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        };
        options.Events.OnRedirectToAccessDenied = context =>
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        };
    });
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(SessionAuthentication.AccountMaintenancePolicy, policy => policy.RequireAuthenticatedUser())
    .AddPolicy(AdministrationPermissions.Identity, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new AdministrationPermissionRequirement(AdministrationPermissions.Identity, GlobalOnly: true)))
    .AddPolicy(QuotationPermissions.Manage, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new AdministrationPermissionRequirement(QuotationPermissions.Manage, GlobalOnly: true)))
    .AddPolicy(PurchaseOrderPermissions.Manage, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new AdministrationPermissionRequirement(PurchaseOrderPermissions.Manage, GlobalOnly: true)))
    .AddPolicy(QuotationPermissions.ViewPrices, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new AdministrationPermissionRequirement(QuotationPermissions.ViewPrices, GlobalOnly: true)))
    .AddPolicy(SupplierPricePermissions.Manage, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new AdministrationPermissionRequirement(SupplierPricePermissions.Manage, GlobalOnly: true)))
    .AddPolicy(AdministrationPermissions.Organization, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new AdministrationPermissionRequirement(AdministrationPermissions.Organization, GlobalOnly: false)))
    .AddPolicy(AdministrationPermissions.Audit, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new AdministrationPermissionRequirement(AdministrationPermissions.Audit, GlobalOnly: true)))
    .AddPolicy(CategoryPermissions.View, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new AdministrationPermissionRequirement(CategoryPermissions.View, GlobalOnly: true)))
    .AddPolicy(CategoryPermissions.Manage, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new AdministrationPermissionRequirement(CategoryPermissions.Manage, GlobalOnly: true)))
    .AddPolicy(SupplierPermissions.View, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new AdministrationPermissionRequirement(SupplierPermissions.View, GlobalOnly: true)))
    .AddPolicy(SupplierPermissions.Manage, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new AdministrationPermissionRequirement(SupplierPermissions.Manage, GlobalOnly: true)))
    .AddPolicy(OrderCyclePermissions.View, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new AdministrationPermissionRequirement(OrderCyclePermissions.View, GlobalOnly: true)))
    .AddPolicy(OrderCyclePermissions.Manage, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new AdministrationPermissionRequirement(OrderCyclePermissions.Manage, GlobalOnly: true)))
    .AddPolicy(RequisitionPermissions.Create, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new AdministrationPermissionRequirement(RequisitionPermissions.Create, GlobalOnly: false, PermissionScope.Own)))
    .AddPolicy(RequisitionPermissions.Edit, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new AdministrationPermissionRequirement(RequisitionPermissions.Edit, GlobalOnly: false, PermissionScope.Own)))
    .AddPolicy(RequisitionPermissions.Submit, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new AdministrationPermissionRequirement(RequisitionPermissions.Submit, GlobalOnly: false, PermissionScope.Own)))
    .AddPolicy(RequisitionPermissions.Cancel, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new AdministrationPermissionRequirement(RequisitionPermissions.Cancel, GlobalOnly: false, PermissionScope.Own)))
    .AddPolicy(RequisitionPermissions.Consolidate, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(new AdministrationPermissionRequirement(RequisitionPermissions.Consolidate, GlobalOnly: true)))
    .AddPolicy(RequisitionPermissions.Approve, policy => policy.RequireAuthenticatedUser()
        .AddRequirements(
            new AdministrationPermissionRequirement(RequisitionPermissions.Approve, GlobalOnly: false, PermissionScope.Assigned),
            new AdministrationPermissionRequirement(RequisitionPermissions.Approve, GlobalOnly: false, PermissionScope.Department)))
    .SetDefaultPolicy(new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .RequireClaim(SessionAuthentication.PasswordChangedClaim, "true")
        .Build())
    .SetFallbackPolicy(new AuthorizationPolicyBuilder()
        .RequireAssertion(context =>
            context.Resource is HttpContext httpContext && httpContext.GetEndpoint() is null ||
            context.User.Identity?.IsAuthenticated == true &&
            context.User.HasClaim(SessionAuthentication.PasswordChangedClaim, "true"))
        .Build());
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    foreach (var policy in new[] { SessionAuthentication.LoginRateLimit, AccountRecovery.RateLimitPolicy })
    {
        options.AddPolicy(policy, context =>
            RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 10,
                    Window = TimeSpan.FromMinutes(1)
                }));
    }
});
builder.Services.AddIdentityCore<ApplicationUser>(options =>
{
    options.User.RequireUniqueEmail = true;
    options.Password.RequiredLength = 12;
    options.Password.RequireDigit = false;
    options.Password.RequireLowercase = false;
    options.Password.RequireUppercase = false;
    options.Password.RequireNonAlphanumeric = false;
    options.Lockout.AllowedForNewUsers = true;
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    options.Stores.MaxLengthForKeys = 128;
})
    .AddRoles<ApplicationRole>()
    .AddEntityFrameworkStores<OfficeSupplyDbContext>()
    .AddSignInManager()
    .AddDefaultTokenProviders();
builder.Services.Configure<DataProtectionTokenProviderOptions>(options => options.TokenLifespan = TimeSpan.FromHours(1));
builder.Services.AddControllers(options => options.Filters.Add<ValidateApiAntiforgeryFilter>())
    .AddJsonOptions(options =>
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false)));
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-XSRF-TOKEN";
    options.SuppressReadingTokenFromFormBody = true;
    options.Cookie.Name = "__Host-qlvpp-antiforgery";
    options.Cookie.Path = "/";
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
});
builder.Services.AddOpenApi(options => options
    .AddOperationTransformer(MutationOpenApiHeaders.AddAsync)
    .AddOperationTransformer((operation, _, _) =>
    {
        if (operation.Responses?.TryGetValue("200", out var response) == true &&
            response.Content?.TryGetValue("text/csv", out var csv) == true && csv is OpenApiMediaType media)
            media.Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "binary" };
        return Task.CompletedTask;
    }));
builder.Services.AddProblemDetails(options =>
    options.CustomizeProblemDetails = context =>
    {
        context.ProblemDetails.Instance ??= context.HttpContext.Request.Path;
        context.ProblemDetails.Extensions["traceId"] =
            Activity.Current?.Id ?? context.HttpContext.TraceIdentifier;
    });
builder.Services.AddOpenTelemetry().WithTracing(tracing => tracing.AddAspNetCoreInstrumentation());
builder.Services.AddSerilog((_, configuration) =>
    configuration.ReadFrom.Configuration(builder.Configuration).Enrich.FromLogContext());

var app = builder.Build();

if (provisionAdministrator)
{
    Environment.ExitCode = await ProvisionAdministratorCommand.ExecuteAsync(app.Services, args);
    await app.DisposeAsync();
    return;
}

app.UseSerilogRequestLogging(options =>
    options.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
        diagnosticContext.Set("TraceId", Activity.Current?.Id ?? httpContext.TraceIdentifier));
app.Use(async (context, next) =>
{
    context.Response.OnStarting(() =>
    {
        var headers = context.Response.Headers;
        if (!headers.ContainsKey("Content-Security-Policy"))
        {
            headers.ContentSecurityPolicy = "default-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";
        }
        headers.XContentTypeOptions = "nosniff";
        headers["Referrer-Policy"] = "no-referrer";
        return Task.CompletedTask;
    });
    await next(context);
});
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
}
else
{
    app.UseHsts();
}

app.UseHttpsRedirection();
var spa = app.Environment.WebRootFileProvider.GetFileInfo("index.html");
if (spa.Exists)
{
    const string spaPolicy = "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; " +
        "img-src 'self' data:; base-uri 'self'; form-action 'self'; frame-ancestors 'none'; object-src 'none'";
    app.UseStaticFiles(new StaticFileOptions
    {
        OnPrepareResponse = context =>
        {
            if (context.File.Name == "index.html")
            {
                context.Context.Response.Headers.ContentSecurityPolicy = spaPolicy;
                context.Context.Response.Headers.CacheControl = "no-store";
            }
        }
    });
    app.MapFallback(async context =>
    {
        if ((!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method)) ||
            context.Request.Path.StartsWithSegments("/api") || context.Request.Path.StartsWithSegments("/health"))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        context.Response.Headers.ContentSecurityPolicy = spaPolicy;
        context.Response.Headers.CacheControl = "no-store";
        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.SendFileAsync(spa, context.RequestAborted);
    }).AllowAnonymous();
}

app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapHealthChecks("/health/live", new() { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new() { Predicate = registration => registration.Tags.Contains("ready") }).AllowAnonymous();

app.Run();

public partial class Program;
