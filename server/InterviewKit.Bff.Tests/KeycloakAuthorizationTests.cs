using System.Net;
using System.Text;
using InterviewKit.Bff;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace InterviewKit.Bff.Tests;

public sealed class KeycloakAuthorizationTests
{
    [Fact]
    public async Task AllowsEnabledUserWithExplicitRole()
    {
        var service = CreateService((request, _) => Task.FromResult(Respond(request.RequestUri!.AbsolutePath)));

        var result = await service.CheckAsync("user-1", CancellationToken.None);

        Assert.Equal(AccessCheck.Allowed, result);
    }

    [Fact]
    public async Task DeniesDisabledUserAndUserWithoutRole()
    {
        var disabled = CreateService((request, _) => Task.FromResult(
            request.RequestUri!.AbsolutePath.EndsWith("/users/user-1", StringComparison.Ordinal)
                ? Json(HttpStatusCode.OK, """{"enabled":false}""")
                : Respond(request.RequestUri.AbsolutePath)));
        var noRole = CreateService((request, _) => Task.FromResult(
            request.RequestUri!.AbsolutePath.EndsWith("/role-mappings/realm", StringComparison.Ordinal)
                ? Json(HttpStatusCode.OK, """[{"name":"other-role"}]""")
                : Respond(request.RequestUri.AbsolutePath)));

        Assert.Equal(AccessCheck.Denied, await disabled.CheckAsync("user-1", CancellationToken.None));
        Assert.Equal(AccessCheck.Denied, await noRole.CheckAsync("user-1", CancellationToken.None));
    }

    [Fact]
    public async Task FailsClosedWhenKeycloakIsUnavailable()
    {
        var service = CreateService((_, _) => throw new HttpRequestException("offline"));

        var result = await service.CheckAsync("user-1", CancellationToken.None);

        Assert.Equal(AccessCheck.Unavailable, result);
    }

    [Fact]
    public async Task FailsClosedWhenKeycloakRejectsAdminTokenRequest()
    {
        var service = CreateService((_, _) => Task.FromResult(
            Json(HttpStatusCode.ServiceUnavailable, """{"error":"temporarily_unavailable"}""")));

        var result = await service.CheckAsync("user-1", CancellationToken.None);

        Assert.Equal(AccessCheck.Unavailable, result);
    }

    private static KeycloakAuthorization CreateService(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
    {
        var handler = new DelegateHandler(send);
        var factory = new TestHttpClientFactory(handler);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Authentication:Authority"] = "http://127.0.0.1:8080/realms/interview-kit",
            ["Keycloak:Realm"] = "interview-kit",
            ["Keycloak:AdminClientId"] = "admin-client",
            ["Keycloak:AdminClientSecret"] = "local-secret",
            ["Keycloak:AuthorizationRole"] = "interview-kit-user",
        }).Build();

        return new KeycloakAuthorization(factory, configuration, NullLogger<KeycloakAuthorization>.Instance);
    }

    private static HttpResponseMessage Respond(string path) => path switch
    {
        "/realms/interview-kit/protocol/openid-connect/token" =>
            Json(HttpStatusCode.OK, """{"access_token":"server-token"}"""),
        "/admin/realms/interview-kit/users/user-1" =>
            Json(HttpStatusCode.OK, """{"enabled":true}"""),
        "/admin/realms/interview-kit/users/user-1/role-mappings/realm" =>
            Json(HttpStatusCode.OK, """[{"name":"interview-kit-user"}]"""),
        _ => Json(HttpStatusCode.NotFound, "{}"),
    };

    private static HttpResponseMessage Json(HttpStatusCode status, string body) => new(status)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json"),
    };

    private sealed class DelegateHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) => send(request, cancellationToken);
    }

    private sealed class TestHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }
}
