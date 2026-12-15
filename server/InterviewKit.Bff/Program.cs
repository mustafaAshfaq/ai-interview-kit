using System.Net;
using System.Security.Claims;
using InterviewKit.Bff;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Antiforgery;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 5080));
builder.Services.AddDataProtection();
builder.Services.AddDistributedMemoryCache();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHttpClient(
    nameof(KeycloakAuthorization),
    client => client.Timeout = TimeSpan.FromSeconds(5));
builder.Services.AddHttpClient("KeycloakLogout", client => client.Timeout = TimeSpan.FromSeconds(5));
builder.Services.AddScoped<IKeycloakAuthorization, KeycloakAuthorization>();
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("CurrentAuthorizedUser", policy => policy.RequireAuthenticatedUser());
});
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.Name = "interview-kit.csrf";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = CookieSecurePolicy.None;
});

var authority = builder.Configuration["Authentication:Authority"]
    ?? throw new InvalidOperationException("Authentication:Authority must be configured.");
var clientId = builder.Configuration["Authentication:ClientId"]
    ?? throw new InvalidOperationException("Authentication:ClientId must be configured.");
var clientSecret = builder.Configuration["Authentication:ClientSecret"] ?? string.Empty;

builder.Services
    .AddAuthentication(options =>
    {
        options.DefaultAuthenticateScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        options.DefaultSignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = CookieAuthenticationDefaults.AuthenticationScheme;
    })
    .AddCookie(options =>
    {
        options.Cookie.Name = "interview-kit.session";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.None;
        options.ExpireTimeSpan = TimeSpan.FromHours(12);
        options.SlidingExpiration = false;
        options.Events.OnRedirectToLogin = context =>
        {
            if (context.Request.Path.StartsWithSegments("/bff"))
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            }

            context.Response.Redirect(context.RedirectUri);
            return Task.CompletedTask;
        };
        options.Events.OnRedirectToAccessDenied = context =>
        {
            if (context.Response.StatusCode != StatusCodes.Status503ServiceUnavailable)
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
            }

            return Task.CompletedTask;
        };
    })
    .AddOpenIdConnect(OpenIdConnectDefaults.AuthenticationScheme, options =>
    {
        options.Authority = authority;
        options.ClientId = clientId;
        options.ClientSecret = clientSecret;
        options.ResponseType = "code";
        options.UsePkce = true;
        options.SaveTokens = true;
        options.MapInboundClaims = false;
        options.GetClaimsFromUserInfoEndpoint = false;
        options.RequireHttpsMetadata = false;
        options.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
        options.Scope.Clear();
        options.Scope.Add("openid");
        options.Scope.Add("profile");
        options.CorrelationCookie.SameSite = SameSiteMode.Lax;
        options.CorrelationCookie.SecurePolicy = CookieSecurePolicy.None;
        options.NonceCookie.SameSite = SameSiteMode.Lax;
        options.NonceCookie.SecurePolicy = CookieSecurePolicy.None;
        options.SignedOutCallbackPath = "/signout-callback-oidc";
        options.Events.OnRedirectToIdentityProvider = context =>
        {
            context.ProtocolMessage.RedirectUri = "http://127.0.0.1:5080/signin-oidc";
            return Task.CompletedTask;
        };
        options.Events.OnTokenValidated = async context =>
        {
            var subject = context.Principal?.FindFirst("sub")?.Value;
            if (string.IsNullOrWhiteSpace(subject))
            {
                context.Fail("The identity provider did not return a user subject.");
                return;
            }

            var authorization = context.HttpContext.RequestServices
                .GetRequiredService<IKeycloakAuthorization>();
            var result = await authorization.CheckAsync(
                subject,
                context.HttpContext.RequestAborted);
            if (result != AccessCheck.Allowed)
            {
                context.Fail(result == AccessCheck.Denied
                    ? "This account is not authorized for the interview kit."
                    : "Current application authorization could not be verified.");
            }
        };
    });
builder.Services.AddSingleton<ITicketStore, ServerSideTicketStore>();
builder.Services
    .AddOptions<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme)
    .Configure<ITicketStore>((options, ticketStore) => options.SessionStore = ticketStore);

var app = builder.Build();
app.UseMiddleware<LoopbackOnlyMiddleware>();
app.UseRouting();
app.UseAuthentication();
app.UseMiddleware<CurrentUserAuthorizationMiddleware>();
app.UseAuthorization();

var distributionPath = Path.GetFullPath(
    Path.Combine(app.Environment.ContentRootPath, "..", "..", "dist"));
if (Directory.Exists(distributionPath))
{
    app.Environment.WebRootPath = distributionPath;
    app.Environment.WebRootFileProvider =
        new Microsoft.Extensions.FileProviders.PhysicalFileProvider(distributionPath);
    app.UseDefaultFiles();
    app.UseStaticFiles();
}

app.MapGet("/healthz", () => Results.Ok(new { status = "ok" })).AllowAnonymous();
app.MapGet("/bff/login", async (
    HttpContext context,
    IConfiguration configuration,
    string? returnUrl) =>
{
    var redirectUri = GetSafeReturnUri(returnUrl, configuration);
    await context.ChallengeAsync(
        OpenIdConnectDefaults.AuthenticationScheme,
        new AuthenticationProperties { RedirectUri = redirectUri });
    return Results.Empty;
}).AllowAnonymous();

app.MapGet("/bff/me", (ClaimsPrincipal user) => Results.Ok(new
{
    name = user.Identity?.Name
        ?? user.FindFirst("preferred_username")?.Value
        ?? user.FindFirst("sub")?.Value,
})).RequireAuthorization("CurrentAuthorizedUser");

app.MapGet("/bff/csrf", (HttpContext context, IAntiforgery antiforgery) =>
{
    var tokens = antiforgery.GetAndStoreTokens(context);
    return Results.Ok(new { requestToken = tokens.RequestToken });
}).RequireAuthorization();

app.MapPost("/bff/logout", async (
    HttpContext context,
    IAntiforgery antiforgery,
    IConfiguration configuration,
    IHttpClientFactory clients,
    ILoggerFactory loggerFactory,
    string? returnUrl) =>
{
    try
    {
        await antiforgery.ValidateRequestAsync(context);
    }
    catch (AntiforgeryValidationException)
    {
        return Results.BadRequest(new { error = "A valid CSRF token is required." });
    }

    var logger = loggerFactory.CreateLogger("KeycloakLogout");
    var refreshToken = await context.GetTokenAsync("refresh_token");
    var clientSecret = configuration["Authentication:ClientSecret"];
    if (string.IsNullOrWhiteSpace(refreshToken) || string.IsNullOrWhiteSpace(clientSecret))
    {
        logger.LogWarning("Keycloak logout cannot proceed without a refresh token and client secret.");
        return Results.Problem("Identity provider sign-out is unavailable; try again.", statusCode: 503);
    }

    var authority = configuration["Authentication:Authority"]!.TrimEnd('/');
    var clientId = configuration["Authentication:ClientId"]!;
    try
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{authority}/protocol/openid-connect/logout")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = clientId,
                ["client_secret"] = clientSecret,
                ["refresh_token"] = refreshToken,
            }),
        };
        using var response = await clients.CreateClient("KeycloakLogout").SendAsync(request, context.RequestAborted);
        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning("Keycloak logout failed with status {Status}.", response.StatusCode);
            return Results.Problem("Identity provider sign-out failed; try again.", statusCode: 503);
        }
    }
    catch (HttpRequestException exception)
    {
        logger.LogWarning(exception, "Keycloak logout could not reach the provider.");
        return Results.Problem("Identity provider sign-out is unavailable; try again.", statusCode: 503);
    }
    catch (OperationCanceledException) when (!context.RequestAborted.IsCancellationRequested)
    {
        logger.LogWarning("Keycloak logout timed out.");
        return Results.Problem("Identity provider sign-out timed out; try again.", statusCode: 503);
    }

    await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    return Results.Redirect(GetSafeReturnUri(returnUrl, configuration));
}).RequireAuthorization();

app.MapFallbackToFile("index.html").AllowAnonymous();
app.Run();

static string GetSafeReturnUri(string? returnUrl, IConfiguration configuration)
{
    const string defaultPath = "/preview";
    var requested = string.IsNullOrWhiteSpace(returnUrl) ? defaultPath : returnUrl;
    var origins = configuration.GetSection("Frontend:AllowedOrigins").Get<string[]>()
        ?? ["http://127.0.0.1:5080"];

    if (Uri.TryCreate(requested, UriKind.Absolute, out var absolute)
        && origins.Contains(absolute.GetLeftPart(UriPartial.Authority), StringComparer.OrdinalIgnoreCase)
        && IsAllowedPath(absolute.AbsolutePath))
    {
        return absolute.ToString();
    }

    if (requested.StartsWith("/", StringComparison.Ordinal)
        && !requested.StartsWith("//", StringComparison.Ordinal)
        && !requested.Contains('\\')
        && Uri.TryCreate(requested, UriKind.Relative, out _)
        && IsAllowedPath(requested))
    {
        return requested;
    }

    return defaultPath;
}

static bool IsAllowedPath(string path) =>
    path.Equals("/", StringComparison.Ordinal)
    || path.Equals("/preview", StringComparison.Ordinal)
    || path.Equals("/preview/", StringComparison.Ordinal);

public partial class Program;
