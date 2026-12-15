using System.Security.Claims;
using System.Text;
using InterviewKit.Bff;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace InterviewKit.Bff.Tests;

public sealed class BffEndpointTests : IClassFixture<BffApplicationFactory>
{
    private readonly BffApplicationFactory factory;

    public BffEndpointTests(BffApplicationFactory factory) => this.factory = factory;

    [Fact]
    public void SessionCookieUsesLocalOnlyAbsoluteLifetime()
    {
        var options = factory.Services
            .GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme);

        Assert.Equal("interview-kit.session", options.Cookie.Name);
        Assert.True(options.Cookie.HttpOnly);
        Assert.Equal(Microsoft.AspNetCore.Http.SameSiteMode.Lax, options.Cookie.SameSite);
        Assert.Equal(Microsoft.AspNetCore.Http.CookieSecurePolicy.None, options.Cookie.SecurePolicy);
        Assert.Equal(TimeSpan.FromHours(12), options.ExpireTimeSpan);
        Assert.False(options.SlidingExpiration);
    }

    [Fact]
    public async Task LoginStartsAuthorizationCodeFlowWithPkce()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
        });

        var response = await client.GetAsync("/bff/login?returnUrl=http%3A%2F%2Fattacker.test%2Fpreview");

        Assert.Equal(System.Net.HttpStatusCode.Redirect, response.StatusCode);
        var location = response.Headers.Location!.ToString();
        Assert.StartsWith("https://identity.test/authorize?", location, StringComparison.Ordinal);
        Assert.Contains("response_type=code", location, StringComparison.Ordinal);
        Assert.Contains(
            "redirect_uri=http%3A%2F%2F127.0.0.1%3A5080%2Fsignin-oidc",
            location,
            StringComparison.Ordinal);
        Assert.Contains("code_challenge=", location, StringComparison.Ordinal);
        Assert.Contains("code_challenge_method=S256", location, StringComparison.Ordinal);
        Assert.DoesNotContain("attacker.test", location, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(AccessCheck.Allowed)]
    [InlineData(AccessCheck.Denied)]
    [InlineData(AccessCheck.Unavailable)]
    public async Task SignInRequiresCurrentAuthorization(AccessCheck authorizationResult)
    {
        factory.Authorization.Result = authorizationResult;
        var options = factory.Services
            .GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>()
            .Get(OpenIdConnectDefaults.AuthenticationScheme);
        var context = new TokenValidatedContext(
            new DefaultHttpContext { RequestServices = factory.Services },
            new AuthenticationScheme(
                OpenIdConnectDefaults.AuthenticationScheme,
                OpenIdConnectDefaults.AuthenticationScheme,
                typeof(OpenIdConnectHandler)),
            options,
            new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "user-1")], "oidc")),
            new AuthenticationProperties());

        await options.Events.OnTokenValidated(context);

        Assert.Equal(authorizationResult != AccessCheck.Allowed, context.Result?.Failure is not null);
    }

    [Fact]
    public async Task SignInRejectsIdentityWithoutSubject()
    {
        var options = factory.Services
            .GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>()
            .Get(OpenIdConnectDefaults.AuthenticationScheme);
        var context = new TokenValidatedContext(
            new DefaultHttpContext { RequestServices = factory.Services },
            new AuthenticationScheme(
                OpenIdConnectDefaults.AuthenticationScheme,
                OpenIdConnectDefaults.AuthenticationScheme,
                typeof(OpenIdConnectHandler)),
            options,
            new ClaimsPrincipal(new ClaimsIdentity([new Claim("name", "Local User")], "oidc")),
            new AuthenticationProperties());
        var authorizationCalls = factory.Authorization.CallCount;

        await options.Events.OnTokenValidated(context);

        Assert.NotNull(context.Result?.Failure);
        Assert.Equal(authorizationCalls, factory.Authorization.CallCount);
    }

    [Fact]
    public async Task ProtectedRequestsCheckCurrentAuthorizationAndFailClosed()
    {
        using var client = factory.CreateClient();

        factory.Authorization.Result = AccessCheck.Allowed;
        var allowed = await client.GetAsync("/bff/me");
        Assert.Equal(System.Net.HttpStatusCode.OK, allowed.StatusCode);
        var profile = await allowed.Content.ReadAsStringAsync();
        Assert.Contains("Local User", profile, StringComparison.Ordinal);
        Assert.DoesNotContain("server-id-token", profile, StringComparison.Ordinal);
        Assert.DoesNotContain("server-access-token", profile, StringComparison.Ordinal);
        Assert.DoesNotContain("server-refresh-token", profile, StringComparison.Ordinal);

        factory.Authorization.Result = AccessCheck.Denied;
        var revoked = await client.GetAsync("/bff/me");
        Assert.Equal(System.Net.HttpStatusCode.Forbidden, revoked.StatusCode);

        factory.Authorization.Result = AccessCheck.Unavailable;
        var unavailable = await client.GetAsync("/bff/me");
        Assert.Equal(System.Net.HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
    }

    [Fact]
    public async Task LogoutRequiresCsrfAndEndsTheIdentityProviderSession()
    {
        factory.Authorization.Result = AccessCheck.Allowed;
        factory.LogoutHandler.Status = System.Net.HttpStatusCode.NoContent;
        factory.LogoutHandler.RequestBody = null;
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
        });

        var missingToken = await client.PostAsync("/bff/logout", new StringContent(""));
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, missingToken.StatusCode);
        Assert.Null(factory.LogoutHandler.RequestBody);

        factory.Authorization.Result = AccessCheck.Denied;
        var csrfResponse = await client.GetAsync("/bff/csrf");
        Assert.Equal(System.Net.HttpStatusCode.OK, csrfResponse.StatusCode);
        using var csrf = await System.Text.Json.JsonDocument.ParseAsync(
            await csrfResponse.Content.ReadAsStreamAsync());
        var requestToken = csrf.RootElement.GetProperty("requestToken").GetString();
        using var logout = new StringContent(
            $"__RequestVerificationToken={Uri.EscapeDataString(requestToken!)}",
            Encoding.UTF8,
            "application/x-www-form-urlencoded");

        var response = await client.PostAsync(
            "/bff/logout?returnUrl=http%3A%2F%2F127.0.0.1%3A5173%2Fpreview",
            logout);

        Assert.Equal(System.Net.HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("http://127.0.0.1:5173/preview", response.Headers.Location!.ToString());
        Assert.Equal("/realms/interview-kit/protocol/openid-connect/logout", factory.LogoutHandler.Path);
        Assert.Contains("client_id=interview-kit-bff", factory.LogoutHandler.RequestBody, StringComparison.Ordinal);
        Assert.Contains("client_secret=local-secret", factory.LogoutHandler.RequestBody, StringComparison.Ordinal);
        Assert.Contains("refresh_token=server-refresh-token", factory.LogoutHandler.RequestBody, StringComparison.Ordinal);
        Assert.DoesNotContain("server-", response.Headers.Location.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SuccessfulLogoutInvalidatesTheServerSideCookieSession()
    {
        factory.Authorization.Result = AccessCheck.Allowed;
        factory.LogoutHandler.Status = System.Net.HttpStatusCode.NoContent;
        using var cookieFactory = factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
                services.PostConfigure<AuthenticationOptions>(options =>
                {
                    options.DefaultAuthenticateScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                    options.DefaultChallengeScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                })));
        var properties = new AuthenticationProperties();
        properties.StoreTokens([
            new AuthenticationToken { Name = "refresh_token", Value = "server-refresh-token" },
        ]);
        var identity = new ClaimsIdentity(
            [new Claim("sub", "user-1")], CookieAuthenticationDefaults.AuthenticationScheme);
        var ticket = new AuthenticationTicket(
            new ClaimsPrincipal(identity), properties, CookieAuthenticationDefaults.AuthenticationScheme);
        var key = await cookieFactory.Services.GetRequiredService<ITicketStore>().StoreAsync(ticket);
        var sessionIdentity = new ClaimsIdentity(
            [new Claim("Microsoft.AspNetCore.Authentication.Cookies-SessionId", key)],
            CookieAuthenticationDefaults.AuthenticationScheme);
        var cookieTicket = new AuthenticationTicket(
            new ClaimsPrincipal(sessionIdentity), CookieAuthenticationDefaults.AuthenticationScheme);
        var options = cookieFactory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme);
        using var client = cookieFactory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
        });
        client.DefaultRequestHeaders.Add("Cookie", $"{options.Cookie.Name}={options.TicketDataFormat.Protect(cookieTicket)}");
        Assert.Equal(System.Net.HttpStatusCode.OK, (await client.GetAsync("/bff/me")).StatusCode);
        var csrfResponse = await client.GetAsync("/bff/csrf");
        using var csrf = await System.Text.Json.JsonDocument.ParseAsync(
            await csrfResponse.Content.ReadAsStreamAsync());
        var requestToken = csrf.RootElement.GetProperty("requestToken").GetString();
        using var failedLogout = new StringContent(
            $"__RequestVerificationToken={Uri.EscapeDataString(requestToken!)}",
            Encoding.UTF8,
            "application/x-www-form-urlencoded");
        factory.LogoutHandler.Status = System.Net.HttpStatusCode.ServiceUnavailable;
        var failed = await client.PostAsync("/bff/logout", failedLogout);
        Assert.Equal(System.Net.HttpStatusCode.ServiceUnavailable, failed.StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.OK, (await client.GetAsync("/bff/me")).StatusCode);

        factory.LogoutHandler.Status = System.Net.HttpStatusCode.NoContent;
        using var logout = new StringContent(
            $"__RequestVerificationToken={Uri.EscapeDataString(requestToken!)}",
            Encoding.UTF8,
            "application/x-www-form-urlencoded");

        var response = await client.PostAsync("/bff/logout", logout);

        Assert.Equal(System.Net.HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, (await client.GetAsync("/bff/me")).StatusCode);
        Assert.Null(await cookieFactory.Services.GetRequiredService<ITicketStore>().RetrieveAsync(key));
    }
}

public sealed class BffApplicationFactory : WebApplicationFactory<Program>
{
    public MutableAuthorization Authorization { get; } = new();
    public LogoutHandler LogoutHandler { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration(configuration => configuration.AddInMemoryCollection(
            new Dictionary<string, string?> { ["Authentication:ClientSecret"] = "local-secret" }));
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IKeycloakAuthorization>();
            services.AddSingleton<IKeycloakAuthorization>(Authorization);
            services.AddSingleton<IHttpClientFactory>(new LogoutClientFactory(LogoutHandler));
            services.AddSingleton<IStartupFilter, LoopbackTestStartupFilter>();
            services
                .AddAuthentication(options =>
                {
                    options.DefaultAuthenticateScheme = TestAuthenticationHandler.SchemeName;
                    options.DefaultChallengeScheme = TestAuthenticationHandler.SchemeName;
                })
                .AddScheme<AuthenticationSchemeOptions, TestAuthenticationHandler>(
                    TestAuthenticationHandler.SchemeName,
                    _ => { });
            services.PostConfigure<OpenIdConnectOptions>(
                OpenIdConnectDefaults.AuthenticationScheme,
                options =>
                {
                    var configuration = new OpenIdConnectConfiguration
                    {
                        AuthorizationEndpoint = "https://identity.test/authorize",
                        EndSessionEndpoint = "https://identity.test/logout",
                    };
                    options.Configuration = configuration;
                    options.ConfigurationManager =
                        new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
                });
        });
    }
}

public sealed class LoopbackTestStartupFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) =>
        app =>
        {
            app.Use(async (context, following) =>
            {
                context.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
                await following();
            });
            next(app);
        };
}

public sealed class MutableAuthorization : IKeycloakAuthorization
{
    public AccessCheck Result { get; set; } = AccessCheck.Allowed;
    public int CallCount { get; private set; }

    public Task<AccessCheck> CheckAsync(string subject, CancellationToken cancellationToken)
    {
        CallCount++;
        return Task.FromResult(Result);
    }
}

public sealed class TestAuthenticationHandler(
    Microsoft.Extensions.Options.IOptionsMonitor<AuthenticationSchemeOptions> options,
    Microsoft.Extensions.Logging.ILoggerFactory logger,
    System.Text.Encodings.Web.UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Test";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var identity = new ClaimsIdentity(
            [new Claim("sub", "user-1"), new Claim("name", "Local User")],
            SchemeName,
            "name",
            ClaimTypes.Role);
        var properties = new AuthenticationProperties();
        properties.StoreTokens([
            new AuthenticationToken { Name = "id_token", Value = "server-id-token" },
            new AuthenticationToken { Name = "access_token", Value = "server-access-token" },
            new AuthenticationToken { Name = "refresh_token", Value = "server-refresh-token" },
        ]);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), properties, SchemeName);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}

public sealed class LogoutHandler : HttpMessageHandler
{
    public System.Net.HttpStatusCode Status { get; set; }
    public string? Path { get; private set; }
    public string? RequestBody { get; set; }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Path = request.RequestUri!.AbsolutePath;
        RequestBody = await request.Content!.ReadAsStringAsync(cancellationToken);
        return new HttpResponseMessage(Status);
    }
}

public sealed class LogoutClientFactory(LogoutHandler handler) : IHttpClientFactory
{
    public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
}
