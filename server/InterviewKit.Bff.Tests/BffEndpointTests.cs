using System.Security.Claims;
using System.Text;
using InterviewKit.Bff;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace InterviewKit.Bff.Tests;

public sealed class BffEndpointTests : IClassFixture<BffApplicationFactory>
{
    private readonly BffApplicationFactory factory;

    public BffEndpointTests(BffApplicationFactory factory) => this.factory = factory;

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
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
        });

        var missingToken = await client.PostAsync("/bff/logout", new StringContent(""));
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, missingToken.StatusCode);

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
        Assert.StartsWith("http://127.0.0.1:8080/realms/interview-kit/protocol/openid-connect/logout?",
            response.Headers.Location!.ToString(),
            StringComparison.Ordinal);
        Assert.Contains("client_id=interview-kit-bff", response.Headers.Location.ToString(), StringComparison.Ordinal);
        Assert.Contains(
            "post_logout_redirect_uri=http%3A%2F%2F127.0.0.1%3A5173%2Fpreview",
            response.Headers.Location.ToString(),
            StringComparison.Ordinal);
        Assert.DoesNotContain("server-access-token", response.Headers.Location.ToString(), StringComparison.Ordinal);
    }
}

public sealed class BffApplicationFactory : WebApplicationFactory<Program>
{
    public MutableAuthorization Authorization { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IKeycloakAuthorization>();
            services.AddSingleton<IKeycloakAuthorization>(Authorization);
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

    public Task<AccessCheck> CheckAsync(string subject, CancellationToken cancellationToken) =>
        Task.FromResult(Result);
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
        ]);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), properties, SchemeName);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
