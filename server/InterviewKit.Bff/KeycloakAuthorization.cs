using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;

namespace InterviewKit.Bff;

public enum AccessCheck
{
    Allowed,
    Denied,
    Unavailable,
}

public interface IKeycloakAuthorization
{
    Task<AccessCheck> CheckAsync(string subject, CancellationToken cancellationToken);
}

public sealed class KeycloakAuthorization(
    IHttpClientFactory clients,
    IConfiguration configuration,
    ILogger<KeycloakAuthorization> logger) : IKeycloakAuthorization
{
    public async Task<AccessCheck> CheckAsync(string subject, CancellationToken cancellationToken)
    {
        var authority = configuration["Authentication:Authority"]?.TrimEnd('/');
        var realm = configuration["Keycloak:Realm"];
        var clientId = configuration["Keycloak:AdminClientId"];
        var clientSecret = configuration["Keycloak:AdminClientSecret"];
        var requiredRole = configuration["Keycloak:AuthorizationRole"];
        if (string.IsNullOrWhiteSpace(authority)
            || string.IsNullOrWhiteSpace(realm)
            || string.IsNullOrWhiteSpace(clientId)
            || string.IsNullOrWhiteSpace(clientSecret)
            || string.IsNullOrWhiteSpace(requiredRole))
        {
            logger.LogError("Keycloak authorization is missing required local configuration.");
            return AccessCheck.Unavailable;
        }

        try
        {
            var client = clients.CreateClient(nameof(KeycloakAuthorization));
            using var tokenRequest = new HttpRequestMessage(
                HttpMethod.Post,
                $"{authority}/protocol/openid-connect/token")
            {
                Content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["grant_type"] = "client_credentials",
                    ["client_id"] = clientId,
                    ["client_secret"] = clientSecret,
                }),
            };
            using var tokenResponse = await client.SendAsync(tokenRequest, cancellationToken);
            if (!tokenResponse.IsSuccessStatusCode)
            {
                logger.LogWarning("Keycloak admin token request failed with status {Status}.", tokenResponse.StatusCode);
                return AccessCheck.Unavailable;
            }

            var token = await tokenResponse.Content.ReadFromJsonAsync<TokenResponse>(
                cancellationToken: cancellationToken);
            if (string.IsNullOrWhiteSpace(token?.AccessToken))
            {
                logger.LogWarning("Keycloak admin token response did not contain an access token.");
                return AccessCheck.Unavailable;
            }

            client.DefaultRequestHeaders.Authorization =
                new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token.AccessToken);
            var userUrl = $"{authority.Replace($"/realms/{Uri.EscapeDataString(realm)}", "", StringComparison.Ordinal)}/admin/realms/{Uri.EscapeDataString(realm)}/users/{Uri.EscapeDataString(subject)}";
            using var userResponse = await client.GetAsync(userUrl, cancellationToken);
            if (userResponse.StatusCode == HttpStatusCode.NotFound)
            {
                return AccessCheck.Denied;
            }

            if (!userResponse.IsSuccessStatusCode)
            {
                logger.LogWarning("Keycloak user status check failed with status {Status}.", userResponse.StatusCode);
                return AccessCheck.Unavailable;
            }

            var user = await userResponse.Content.ReadFromJsonAsync<UserStatus>(
                cancellationToken: cancellationToken);
            if (user?.Enabled != true)
            {
                return AccessCheck.Denied;
            }

            var rolesUrl = $"{authority.Replace($"/realms/{Uri.EscapeDataString(realm)}", "", StringComparison.Ordinal)}/admin/realms/{Uri.EscapeDataString(realm)}/users/{Uri.EscapeDataString(subject)}/role-mappings/realm";
            using var rolesResponse = await client.GetAsync(rolesUrl, cancellationToken);
            if (!rolesResponse.IsSuccessStatusCode)
            {
                logger.LogWarning("Keycloak role check failed with status {Status}.", rolesResponse.StatusCode);
                return AccessCheck.Unavailable;
            }

            var roles = await rolesResponse.Content.ReadFromJsonAsync<Role[]>(cancellationToken: cancellationToken);
            return roles?.Any(role => string.Equals(role.Name, requiredRole, StringComparison.Ordinal))
                == true
                ? AccessCheck.Allowed
                : AccessCheck.Denied;
        }
        catch (HttpRequestException exception)
        {
            logger.LogWarning(exception, "Keycloak authorization check could not reach the provider.");
            return AccessCheck.Unavailable;
        }
        catch (JsonException exception)
        {
            logger.LogWarning(exception, "Keycloak authorization response was invalid.");
            return AccessCheck.Unavailable;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Keycloak authorization check timed out.");
            return AccessCheck.Unavailable;
        }
    }

    private sealed record TokenResponse(
        [property: JsonPropertyName("access_token")] string? AccessToken);
    private sealed record UserStatus(bool Enabled);
    private sealed record Role(string? Name);
}

public sealed class CurrentUserAuthorizationMiddleware(
    RequestDelegate next,
    IKeycloakAuthorization keycloak)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var requiresAuthorization = context.GetEndpoint()?.Metadata
            .GetOrderedMetadata<IAuthorizeData>()
            .Any(data => data.Policy == "CurrentAuthorizedUser") == true;
        if (!requiresAuthorization || context.User.Identity?.IsAuthenticated != true)
        {
            await next(context);
            return;
        }

        var subject = context.User.FindFirstValue("sub");
        if (string.IsNullOrWhiteSpace(subject))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        var result = await keycloak.CheckAsync(subject, context.RequestAborted);
        if (result == AccessCheck.Denied)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        if (result == AccessCheck.Unavailable)
        {
            context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return;
        }

        await next(context);
    }
}
