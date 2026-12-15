using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Net.Http.Json;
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
        Assert.Contains("\"ownerKey\":\"user-1\"", profile, StringComparison.Ordinal);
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

    [Fact]
    public async Task PrivateInterviewsSupportCreateListResumeAndOwnerIsolation()
    {
        factory.Interviews.Reset();
        using var owner = factory.CreateClient();
        var token = await GetRequestToken(owner);
        owner.DefaultRequestHeaders.Add("X-CSRF-TOKEN", token);
        var createdResponse = await owner.PostAsJsonAsync(
            "/bff/interviews",
            new CreateInterviewRequest("Candidate One", "Interviewer One"));

        Assert.Equal(System.Net.HttpStatusCode.Created, createdResponse.StatusCode);
        var created = await createdResponse.Content.ReadFromJsonAsync<InterviewDetails>();
        Assert.NotNull(created);
        Assert.Equal("Candidate One", created.CandidateName);
        Assert.Equal("v1", created.TemplateVersion);
        Assert.Equal(22, created.Template.GetProperty("sections")
            .EnumerateArray().Sum(section => section.GetProperty("items").GetArrayLength()));

        var list = await owner.GetFromJsonAsync<InterviewListItem[]>("/bff/interviews");
        Assert.NotNull(list);
        Assert.Contains(list, item => item.Id == created.Id);
        var resumed = await owner.GetFromJsonAsync<InterviewDetails>(
            $"/bff/interviews/{created.Id}");
        Assert.Equal(created.Id, resumed?.Id);

        using var otherOwner = factory.CreateClient();
        otherOwner.DefaultRequestHeaders.Add("X-Test-Subject", "user-2");
        Assert.Equal(
            System.Net.HttpStatusCode.NotFound,
            (await otherOwner.GetAsync($"/bff/interviews/{created.Id}")).StatusCode);
        Assert.Empty(await otherOwner.GetFromJsonAsync<InterviewListItem[]>("/bff/interviews") ?? []);
    }

    [Fact]
    public async Task OwnershipRepairIsNotExposedAsABrowserEndpoint()
    {
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync(
            "/bff/interviews/ownership-repair",
            new
            {
                oldSubject = "old-subject",
                newSubject = "new-subject",
                interviewIds = new[] { Guid.NewGuid() },
            });

        Assert.Equal(System.Net.HttpStatusCode.MethodNotAllowed, response.StatusCode);
    }

    [Fact]
    public async Task PrivateInterviewUpdatesRejectInvalidScoresAndStaleRevisions()
    {
        factory.Interviews.Reset();
        using var client = factory.CreateClient();
        var token = await GetRequestToken(client);
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", token);
        var createdResponse = await client.PostAsJsonAsync(
            "/bff/interviews",
            new CreateInterviewRequest("Candidate Two", ""));
        var created = await createdResponse.Content.ReadFromJsonAsync<InterviewDetails>();
        Assert.NotNull(created);

        var invalid = await client.PutAsJsonAsync(
            $"/bff/interviews/{created.Id}",
            new SaveInterviewRequest(
                created.CandidateName,
                created.InterviewerName,
                created.ActiveItemId,
                created.Revision,
                new Dictionary<string, InterviewAnswer>
                {
                    [created.ActiveItemId] = new("bad score", 6),
                }));
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, invalid.StatusCode);

        var validRequest = new SaveInterviewRequest(
            created.CandidateName,
            created.InterviewerName,
            created.ActiveItemId,
            created.Revision,
            new Dictionary<string, InterviewAnswer>
            {
                [created.ActiveItemId] = new("Evidence remains private.", 4),
            });
        Assert.Equal(
            System.Net.HttpStatusCode.NoContent,
            (await client.PutAsJsonAsync($"/bff/interviews/{created.Id}", validRequest)).StatusCode);
        Assert.Equal(
            System.Net.HttpStatusCode.Conflict,
            (await client.PutAsJsonAsync($"/bff/interviews/{created.Id}", validRequest)).StatusCode);
        var saved = await client.GetFromJsonAsync<InterviewDetails>(
            $"/bff/interviews/{created.Id}");
        Assert.Equal("Evidence remains private.", saved?.Answers[created.ActiveItemId].Notes);
        Assert.Equal(4, saved?.Answers[created.ActiveItemId].Score);
    }

    [Fact]
    public async Task ConcurrentEditsCanBeResolvedWithoutAllowingAnotherOwnerToReadOrWriteThem()
    {
        factory.Interviews.Reset();
        using var owner = factory.CreateClient();
        owner.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await GetRequestToken(owner));
        var createdResponse = await owner.PostAsJsonAsync(
            "/bff/interviews",
            new CreateInterviewRequest("Candidate", "Interviewer"));
        var created = await createdResponse.Content.ReadFromJsonAsync<InterviewDetails>();
        Assert.NotNull(created);

        var firstEditor = new SaveInterviewRequest(
            "Server candidate",
            created.InterviewerName,
            created.ActiveItemId,
            created.Revision,
            new Dictionary<string, InterviewAnswer>
            {
                [created.ActiveItemId] = new("Saved evidence", 4),
            });
        var secondEditor = firstEditor with
        {
            CandidateName = "Draft candidate",
            Answers = new Dictionary<string, InterviewAnswer>
            {
                [created.ActiveItemId] = new("Unsaved evidence", 2),
            },
        };
        var interviewUrl = $"/bff/interviews/{created.Id}";

        Assert.Equal(
            System.Net.HttpStatusCode.NoContent,
            (await owner.PutAsJsonAsync(interviewUrl, firstEditor)).StatusCode);
        Assert.Equal(
            System.Net.HttpStatusCode.Conflict,
            (await owner.PutAsJsonAsync(interviewUrl, secondEditor)).StatusCode);

        var latest = await owner.GetFromJsonAsync<InterviewDetails>(interviewUrl);
        Assert.NotNull(latest);
        Assert.Equal("Server candidate", latest.CandidateName);
        Assert.Equal("Saved evidence", latest.Answers[created.ActiveItemId].Notes);

        var resolution = new SaveInterviewRequest(
            latest.CandidateName,
            latest.InterviewerName,
            latest.ActiveItemId,
            latest.Revision,
            new Dictionary<string, InterviewAnswer>
            {
                [created.ActiveItemId] = new("Unsaved evidence", 4),
            });
        Assert.Equal(
            System.Net.HttpStatusCode.NoContent,
            (await owner.PutAsJsonAsync(interviewUrl, resolution)).StatusCode);
        Assert.Equal(
            System.Net.HttpStatusCode.Conflict,
            (await owner.PutAsJsonAsync(interviewUrl, resolution)).StatusCode);

        var invalidResolution = resolution with
        {
            ExpectedRevision = resolution.ExpectedRevision + 1,
            Answers = new Dictionary<string, InterviewAnswer>
            {
                [created.ActiveItemId] = new("Invalid resolution", 6),
            },
        };
        Assert.Equal(
            System.Net.HttpStatusCode.BadRequest,
            (await owner.PutAsJsonAsync(interviewUrl, invalidResolution)).StatusCode);
        var preserved = await owner.GetFromJsonAsync<InterviewDetails>(interviewUrl);
        Assert.Equal("Server candidate", preserved?.CandidateName);
        Assert.Equal("Unsaved evidence", preserved?.Answers[created.ActiveItemId].Notes);
        Assert.Equal(4, preserved?.Answers[created.ActiveItemId].Score);

        using var otherOwner = factory.CreateClient();
        otherOwner.DefaultRequestHeaders.Add("X-Test-Subject", "user-2");
        otherOwner.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await GetRequestToken(otherOwner));
        Assert.Equal(
            System.Net.HttpStatusCode.NotFound,
            (await otherOwner.GetAsync(interviewUrl)).StatusCode);
        Assert.Equal(
            System.Net.HttpStatusCode.NotFound,
            (await otherOwner.PutAsJsonAsync(interviewUrl, resolution)).StatusCode);
    }

    [Fact]
    public async Task PrivateInterviewTimerActionsRequireCsrfAndAreOwnerScoped()
    {
        factory.Interviews.Reset();
        using var owner = factory.CreateClient();
        owner.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await GetRequestToken(owner));
        var createdResponse = await owner.PostAsJsonAsync(
            "/bff/interviews",
            new CreateInterviewRequest("Timer Candidate", ""));
        var created = await createdResponse.Content.ReadFromJsonAsync<InterviewDetails>();
        Assert.NotNull(created);

        using var withoutCsrf = factory.CreateClient();
        Assert.Equal(
            System.Net.HttpStatusCode.BadRequest,
            (await withoutCsrf.PostAsJsonAsync(
                $"/bff/interviews/{created.Id}/timer",
                new SetInterviewTimerRequest(true))).StatusCode);

        using var otherOwner = factory.CreateClient();
        otherOwner.DefaultRequestHeaders.Add("X-Test-Subject", "user-2");
        otherOwner.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await GetRequestToken(otherOwner));
        Assert.Equal(
            System.Net.HttpStatusCode.NotFound,
            (await otherOwner.PostAsJsonAsync(
                $"/bff/interviews/{created.Id}/timer",
                new SetInterviewTimerRequest(true))).StatusCode);

        Assert.Equal(
            System.Net.HttpStatusCode.BadRequest,
            (await owner.PostAsJsonAsync($"/bff/interviews/{created.Id}/timer", new { })).StatusCode);

        var started = await owner.PostAsJsonAsync(
            $"/bff/interviews/{created.Id}/timer",
            new SetInterviewTimerRequest(true));
        Assert.Equal(System.Net.HttpStatusCode.OK, started.StatusCode);
        var startedState = await started.Content.ReadFromJsonAsync<InterviewTimerState>();
        Assert.True(startedState?.TimerRunning);

        var paused = await owner.PostAsJsonAsync(
            $"/bff/interviews/{created.Id}/timer",
            new SetInterviewTimerRequest(false));
        Assert.Equal(System.Net.HttpStatusCode.OK, paused.StatusCode);
        var pausedState = await paused.Content.ReadFromJsonAsync<InterviewTimerState>();
        Assert.False(pausedState?.TimerRunning);
    }

    [Fact]
    public async Task PrivateInterviewDeletionRequiresCsrfAndOnlyDeletesTheOwnersSelectedInterview()
    {
        using var deletionFactory = new BffApplicationFactory();
        using var owner = deletionFactory.CreateClient();
        owner.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await GetRequestToken(owner));
        var selectedResponse = await owner.PostAsJsonAsync(
            "/bff/interviews",
            new CreateInterviewRequest("Selected Candidate", ""));
        var selected = await selectedResponse.Content.ReadFromJsonAsync<InterviewDetails>();
        var survivorResponse = await owner.PostAsJsonAsync(
            "/bff/interviews",
            new CreateInterviewRequest("Surviving Candidate", ""));
        var survivor = await survivorResponse.Content.ReadFromJsonAsync<InterviewDetails>();
        Assert.NotNull(selected);
        Assert.NotNull(survivor);
        Assert.Equal(2, (await owner.GetFromJsonAsync<InterviewListItem[]>("/bff/interviews"))!.Length);

        using var withoutCsrf = deletionFactory.CreateClient();
        Assert.Equal(
            System.Net.HttpStatusCode.BadRequest,
            (await withoutCsrf.DeleteAsync($"/bff/interviews/{selected.Id}")).StatusCode);

        using var otherOwner = deletionFactory.CreateClient();
        otherOwner.DefaultRequestHeaders.Add("X-Test-Subject", "user-2");
        otherOwner.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await GetRequestToken(otherOwner));
        Assert.Equal(
            System.Net.HttpStatusCode.NotFound,
            (await otherOwner.DeleteAsync($"/bff/interviews/{selected.Id}")).StatusCode);
        Assert.Equal(
            System.Net.HttpStatusCode.NotFound,
            (await otherOwner.GetAsync($"/bff/interviews/{selected.Id}")).StatusCode);

        Assert.Equal(
            System.Net.HttpStatusCode.NoContent,
            (await owner.DeleteAsync($"/bff/interviews/{selected.Id}")).StatusCode);
        Assert.Equal(
            System.Net.HttpStatusCode.NotFound,
            (await owner.GetAsync($"/bff/interviews/{selected.Id}")).StatusCode);
        Assert.Equal(
            [survivor.Id],
            (await owner.GetFromJsonAsync<InterviewListItem[]>("/bff/interviews"))!
                .Select(interview => interview.Id));
    }

    [Fact]
    public async Task PrivateInterviewWritesRequireCsrfAndRejectUnknownItems()
    {
        factory.Interviews.Reset();
        using var client = factory.CreateClient();
        var withoutCsrf = await client.PostAsJsonAsync(
            "/bff/interviews",
            new CreateInterviewRequest("Candidate Three", ""));
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, withoutCsrf.StatusCode);

        var token = await GetRequestToken(client);
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", token);
        var createdResponse = await client.PostAsJsonAsync(
            "/bff/interviews",
            new CreateInterviewRequest("Candidate Three", ""));
        var created = await createdResponse.Content.ReadFromJsonAsync<InterviewDetails>();
        Assert.NotNull(created);
        var invalidItem = await client.PutAsJsonAsync(
            $"/bff/interviews/{created.Id}",
            new SaveInterviewRequest(
                created.CandidateName,
                created.InterviewerName,
                "unknown-item",
                created.Revision,
                new Dictionary<string, InterviewAnswer>()));
        Assert.Equal(System.Net.HttpStatusCode.BadRequest, invalidItem.StatusCode);
    }

    [Fact]
    public async Task LegacyImportIsValidatedOwnerScopedAndIdempotent()
    {
        factory.Interviews.Reset();
        factory.Authorization.Result = AccessCheck.Allowed;
        using var owner = factory.CreateClient();
        var importId = Guid.NewGuid();
        var previewedAt = DateTimeOffset.UtcNow.AddSeconds(-30);
        var request = new ImportInterviewRequest(
            importId,
            new string('a', 64),
            "Imported Candidate",
            "Interviewer",
            DateTimeOffset.UtcNow.AddMinutes(-20),
            "profile-ownership",
            300,
            true,
            previewedAt.AddSeconds(-20).ToUnixTimeMilliseconds(),
            null,
            false,
            null,
            previewedAt,
            new Dictionary<string, InterviewAnswer>
            {
                ["profile-ownership"] = new("Specific evidence", 4),
            });

        using var anonymous = factory.CreateClient();
        anonymous.DefaultRequestHeaders.Add("X-Test-Anonymous", "true");
        Assert.Equal(
            System.Net.HttpStatusCode.Unauthorized,
            (await anonymous.PostAsJsonAsync("/bff/interviews/import", request)).StatusCode);

        Assert.Equal(
            System.Net.HttpStatusCode.BadRequest,
            (await owner.PostAsJsonAsync("/bff/interviews/import", request)).StatusCode);
        owner.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await GetRequestToken(owner));

        using var otherOwner = factory.CreateClient();
        otherOwner.DefaultRequestHeaders.Add("X-Test-Subject", "user-2");
        otherOwner.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await GetRequestToken(otherOwner));
        var otherImport = await otherOwner.PostAsJsonAsync("/bff/interviews/import", request);
        Assert.Equal(System.Net.HttpStatusCode.Created, otherImport.StatusCode);
        var otherInterview = await otherImport.Content.ReadFromJsonAsync<InterviewDetails>();
        Assert.NotNull(otherInterview);

        var response = await owner.PostAsJsonAsync("/bff/interviews/import", request);
        Assert.Equal(System.Net.HttpStatusCode.Created, response.StatusCode);
        var imported = await response.Content.ReadFromJsonAsync<InterviewDetails>();
        Assert.NotNull(imported);
        Assert.Equal("Specific evidence", imported.Answers["profile-ownership"].Notes);
        Assert.True(imported.TimerRunning);
        Assert.InRange(imported.RemainingSeconds, 240, 270);

        var replay = await owner.PostAsJsonAsync("/bff/interviews/import", request);
        Assert.Equal(System.Net.HttpStatusCode.OK, replay.StatusCode);
        var repeated = await replay.Content.ReadFromJsonAsync<InterviewDetails>();
        Assert.Equal(imported.Id, repeated?.Id);
        Assert.Single(await owner.GetFromJsonAsync<InterviewListItem[]>("/bff/interviews") ?? []);
        var changedSource = await owner.PostAsJsonAsync(
            "/bff/interviews/import",
            request with { SourceFingerprint = new string('b', 64) });
        Assert.Equal(System.Net.HttpStatusCode.Conflict, changedSource.StatusCode);
        Assert.Equal(
            System.Net.HttpStatusCode.NotFound,
            (await otherOwner.GetAsync($"/bff/interviews/{imported.Id}")).StatusCode);
    }

    [Fact]
    public async Task LegacyImportRejectsInvalidEvidenceAndRequiresConfirmedTimerCorrection()
    {
        factory.Interviews.Reset();
        factory.Authorization.Result = AccessCheck.Allowed;
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await GetRequestToken(client));
        var request = ValidImportRequest() with
        {
            Answers = new Dictionary<string, InterviewAnswer>
            {
                ["unknown-item"] = new("Do not drop this note", 4),
            },
        };
        Assert.Equal(
            System.Net.HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/bff/interviews/import", request)).StatusCode);

        request = ValidImportRequest() with
        {
            Answers = new Dictionary<string, InterviewAnswer>
            {
                ["profile-ownership"] = new("Invalid score", 0),
            },
        };
        Assert.Equal(
            System.Net.HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/bff/interviews/import", request)).StatusCode);

        request = ValidImportRequest() with
        {
            TimerRunning = true,
            LastTickAtMilliseconds = null,
        };
        Assert.Equal(
            System.Net.HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/bff/interviews/import", request)).StatusCode);

        request = ValidImportRequest() with
        {
            TimerRunning = true,
            LastTickAtMilliseconds = request.PreviewedAt!.Value.AddSeconds(5).ToUnixTimeMilliseconds(),
        };
        Assert.Equal(
            System.Net.HttpStatusCode.BadRequest,
            (await client.PostAsJsonAsync("/bff/interviews/import", request)).StatusCode);

        request = request with
        {
            CorrectedRemainingSeconds = 120,
            TimerCorrectionConfirmed = true,
            TimerCorrectionConfirmedAt = DateTimeOffset.UtcNow,
        };
        Assert.Equal(
            System.Net.HttpStatusCode.Created,
            (await client.PostAsJsonAsync("/bff/interviews/import", request)).StatusCode);
    }

    private static ImportInterviewRequest ValidImportRequest()
    {
        var previewedAt = DateTimeOffset.UtcNow.AddSeconds(-30);
        return new ImportInterviewRequest(
            Guid.NewGuid(),
            new string('a', 64),
            "Imported Candidate",
            "Interviewer",
            DateTimeOffset.UtcNow.AddMinutes(-10),
            "profile-ownership",
            240,
            false,
            null,
            null,
            false,
            null,
            previewedAt,
            new Dictionary<string, InterviewAnswer>
        {
            ["profile-ownership"] = new("Evidence", 4),
        });
    }

    private static async Task<string> GetRequestToken(HttpClient client)
    {
        using var response = await client.GetAsync("/bff/csrf");
        response.EnsureSuccessStatusCode();
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.GetProperty("requestToken").GetString()!;
    }
}

public sealed class LegacyInterviewItemMappingTests
{
    [Fact]
    public void ReviewedMappingCoversTheCurrentCatalogAndRejectsUnknownItems()
    {
        var catalog = new InterviewCatalog();
        foreach (var (itemId, _) in catalog.GetItems(catalog.Version))
        {
            Assert.True(LegacyInterviewItemMapping.TryMap(itemId, out var mapped));
            Assert.Equal(itemId, mapped);
        }

        Assert.False(LegacyInterviewItemMapping.TryMap("unreviewed-item", out _));
    }
}

public sealed class BffApplicationFactory : WebApplicationFactory<Program>
{
    public MutableAuthorization Authorization { get; } = new();
    public LogoutHandler LogoutHandler { get; } = new();
    public FakeInterviewRepository Interviews { get; } = new(new InterviewCatalog());

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration(configuration => configuration.AddInMemoryCollection(
            new Dictionary<string, string?> { ["Authentication:ClientSecret"] = "local-secret" }));
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IKeycloakAuthorization>();
            services.AddSingleton<IKeycloakAuthorization>(Authorization);
            services.RemoveAll<IInterviewRepository>();
            services.AddSingleton<IInterviewRepository>(Interviews);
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
    public Queue<AccessCheck> NextResults { get; } = new();

    public Task<AccessCheck> CheckAsync(string subject, CancellationToken cancellationToken)
    {
        CallCount++;
        return Task.FromResult(NextResults.TryDequeue(out var result) ? result : Result);
    }
}

public sealed class FakeInterviewRepository(InterviewCatalog catalog) : IInterviewRepository
{
    private readonly Dictionary<Guid, (string Owner, InterviewDetails Interview)> records = [];
    private readonly Dictionary<Guid, (int RemainingSeconds, DateTimeOffset? StartedAt)> timers = [];
    private readonly Dictionary<(string Owner, Guid ImportId), (Guid Id, string Fingerprint)> imports = [];
    public List<(Guid RepairId, string OldOwner, string NewOwner, Guid[] InterviewIds, string PerformedBy)>
        OwnershipRepairs { get; } = [];

    public void Reset()
    {
        records.Clear();
        timers.Clear();
        imports.Clear();
        OwnershipRepairs.Clear();
    }

    public Task<IReadOnlyList<InterviewListItem>> ListAsync(
        string ownerId,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<InterviewListItem> result = records.Values
            .Where(record => record.Owner == ownerId)
            .Select(record => new InterviewListItem(
                record.Interview.Id,
                record.Interview.CandidateName,
                record.Interview.InterviewerName,
                record.Interview.StartedAt,
                record.Interview.TemplateVersion,
                record.Interview.Revision))
            .ToArray();
        return Task.FromResult(result);
    }

    public Task<InterviewDetails?> GetAsync(
        Guid id,
        string ownerId,
        CancellationToken cancellationToken)
    {
        var result = records.TryGetValue(id, out var record) && record.Owner == ownerId
            ? ReadWithCurrentTimer(record.Interview)
            : null;
        return Task.FromResult(result);
    }

    public Task<bool> DeleteAsync(
        Guid id,
        string ownerId,
        CancellationToken cancellationToken)
    {
        if (!records.TryGetValue(id, out var record) || record.Owner != ownerId)
        {
            return Task.FromResult(false);
        }

        records.Remove(id);
        timers.Remove(id);
        return Task.FromResult(true);
    }

    public Task<InterviewDetails> CreateAsync(
        string ownerId,
        string candidateName,
        string interviewerName,
        CancellationToken cancellationToken)
    {
        var interview = new InterviewDetails(
            Guid.NewGuid(),
            candidateName,
            interviewerName,
            DateTimeOffset.UtcNow,
            catalog.Version,
            catalog.FirstItemId,
            3600,
            false,
            1,
            new Dictionary<string, InterviewAnswer>(),
            catalog.Snapshot);
        records.Add(interview.Id, (ownerId, interview));
        timers.Add(interview.Id, (3600, null));
        return Task.FromResult(interview);
    }

    public Task<InterviewImportResult> ImportAsync(
        string ownerId,
        ImportInterviewData request,
        CancellationToken cancellationToken)
    {
        if (imports.TryGetValue((ownerId, request.ImportId), out var existing))
        {
            if (!string.Equals(existing.Fingerprint, request.SourceFingerprint, StringComparison.Ordinal))
            {
                return Task.FromResult(new InterviewImportResult(null, true, true));
            }

            return Task.FromResult(new InterviewImportResult(
                ReadWithCurrentTimer(records[existing.Id].Interview),
                true));
        }

        var id = Guid.NewGuid();
        var timerStartedAt = request.TimerRunningAtPreview
            && request.RemainingSecondsAtPreview > 0
                ? request.PreviewedAt
                : (DateTimeOffset?)null;
        var timer = InterviewTimer.Calculate(
            request.RemainingSecondsAtPreview,
            timerStartedAt,
            TimeProvider.System.GetUtcNow());
        var interview = new InterviewDetails(
            id,
            request.CandidateName,
            request.InterviewerName,
            request.StartedAt,
            catalog.Version,
            request.ActiveItemId,
            timer.RemainingSeconds,
            timer.TimerRunning,
            1,
            request.Answers,
            catalog.Snapshot);
        records.Add(id, (ownerId, interview));
        timers.Add(id, (request.RemainingSecondsAtPreview, timerStartedAt));
        imports.Add((ownerId, request.ImportId), (id, request.SourceFingerprint));
        return Task.FromResult(new InterviewImportResult(
            ReadWithCurrentTimer(interview),
            false));
    }

    public Task<InterviewUpdateResult> UpdateAsync(
        Guid id,
        string ownerId,
        SaveInterviewRequest request,
        CancellationToken cancellationToken)
    {
        if (!records.TryGetValue(id, out var record) || record.Owner != ownerId)
        {
            return Task.FromResult(InterviewUpdateResult.NotFound);
        }

        if (record.Interview.Revision != request.ExpectedRevision)
        {
            return Task.FromResult(InterviewUpdateResult.Conflict);
        }

        records[id] = (ownerId, record.Interview with
        {
            CandidateName = request.CandidateName!,
            InterviewerName = request.InterviewerName!,
            ActiveItemId = request.ActiveItemId!,
            Revision = record.Interview.Revision + 1,
            Answers = request.Answers!,
        });
        return Task.FromResult(InterviewUpdateResult.Updated);
    }

    public Task<InterviewTimerState?> SetTimerRunningAsync(
        Guid id,
        string ownerId,
        bool running,
        CancellationToken cancellationToken)
    {
        if (!records.TryGetValue(id, out var record) || record.Owner != ownerId)
        {
            return Task.FromResult<InterviewTimerState?>(null);
        }

        var stored = timers[id];
        var now = TimeProvider.System.GetUtcNow();
        var current = InterviewTimer.Calculate(stored.RemainingSeconds, stored.StartedAt, now);
        var remaining = stored.RemainingSeconds;
        DateTimeOffset? startedAt = stored.StartedAt;
        if (startedAt is not null && (!running || !current.TimerRunning))
        {
            remaining = current.RemainingSeconds;
            startedAt = null;
        }
        else if (startedAt is null && running && current.RemainingSeconds > 0)
        {
            startedAt = now;
        }

        timers[id] = (remaining, startedAt);
        var updated = InterviewTimer.Calculate(remaining, startedAt, now);
        records[id] = (ownerId, record.Interview with
        {
            RemainingSeconds = updated.RemainingSeconds,
            TimerRunning = updated.TimerRunning,
        });
        return Task.FromResult<InterviewTimerState?>(updated);
    }

    public Task<Guid> RepairOwnershipAsync(
        string oldOwnerId,
        string newOwnerId,
        IReadOnlyCollection<Guid> interviewIds,
        string performedBy,
        CancellationToken cancellationToken)
    {
        var ids = interviewIds.ToArray();
        if (ids.Any(id => !records.TryGetValue(id, out var record) || record.Owner != oldOwnerId))
        {
            throw new InterviewOwnershipRepairException("Every selected interview must belong to the verified old identity.");
        }

        foreach (var id in ids)
        {
            records[id] = (newOwnerId, records[id].Interview);
        }

        var repairId = Guid.NewGuid();
        OwnershipRepairs.Add((repairId, oldOwnerId, newOwnerId, ids, performedBy));
        return Task.FromResult(repairId);
    }

    private InterviewDetails ReadWithCurrentTimer(InterviewDetails interview)
    {
        var stored = timers[interview.Id];
        var current = InterviewTimer.Calculate(
            stored.RemainingSeconds,
            stored.StartedAt,
            TimeProvider.System.GetUtcNow());
        return interview with
        {
            RemainingSeconds = current.RemainingSeconds,
            TimerRunning = current.TimerRunning,
        };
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
        if (Request.Headers["X-Test-Anonymous"] == "true")
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var subject = Request.Headers["X-Test-Subject"].FirstOrDefault() ?? "user-1";
        var identity = new ClaimsIdentity(
            [new Claim("sub", subject), new Claim("name", "Local User")],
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
