using System.Net;
using System.Security.Claims;
using InterviewKit.Bff;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Antiforgery;
using Npgsql;

var ownershipRepairRequested = InterviewOwnershipRepairCommand.IsRequested(args);
var builder = WebApplication.CreateBuilder(
    ownershipRepairRequested ? Array.Empty<string>() : args);

builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 5080));
builder.Services.AddDataProtection();
builder.Services.AddDistributedMemoryCache();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<InterviewCatalog>();
builder.Services.AddSingleton<NpgsqlDataSource>(serviceProvider =>
{
    var connectionString = serviceProvider.GetRequiredService<IConfiguration>()
        .GetConnectionString("Interviews");
    if (string.IsNullOrWhiteSpace(connectionString))
    {
        throw new InvalidOperationException(
            "ConnectionStrings:Interviews must be configured before private interviews can be used.");
    }

    return NpgsqlDataSource.Create(connectionString);
});
builder.Services.AddSingleton<IInterviewRepository, PostgresInterviewRepository>();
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
    ownerKey = GetOwnerId(user),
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

app.MapGet("/bff/interviews", async (
    ClaimsPrincipal user,
    IInterviewRepository interviews,
    CancellationToken cancellationToken) =>
{
    var ownerId = GetOwnerId(user);
    return ownerId is null
        ? Results.Unauthorized()
        : Results.Ok(await interviews.ListAsync(ownerId, cancellationToken));
}).RequireAuthorization("CurrentAuthorizedUser");

app.MapPost("/bff/interviews", async (
    HttpContext context,
    CreateInterviewRequest request,
    IAntiforgery antiforgery,
    IInterviewRepository interviews,
    CancellationToken cancellationToken) =>
{
    if (!await HasValidCsrfToken(context, antiforgery))
    {
        return Results.BadRequest(new { error = "A valid CSRF token is required." });
    }

    var ownerId = GetOwnerId(context.User);
    var candidateName = request.CandidateName?.Trim();
    var interviewerName = request.InterviewerName?.Trim() ?? string.Empty;
    if (ownerId is null)
    {
        return Results.Unauthorized();
    }

    if (string.IsNullOrWhiteSpace(candidateName) || candidateName.Length > 200
        || interviewerName.Length > 200)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(candidateName) || candidateName.Length > 200)
        {
            errors["candidateName"] = ["Candidate name is required and must be 200 characters or fewer."];
        }

        if (interviewerName.Length > 200)
        {
            errors["interviewerName"] = ["Interviewer name must be 200 characters or fewer."];
        }

        return Results.ValidationProblem(errors);
    }

    var created = await interviews.CreateAsync(ownerId, candidateName, interviewerName, cancellationToken);
    return Results.Created($"/bff/interviews/{created.Id}", created);
}).RequireAuthorization("CurrentAuthorizedUser");

app.MapPost("/bff/interviews/import", async (
    HttpContext context,
    ImportInterviewRequest request,
    IAntiforgery antiforgery,
    InterviewCatalog catalog,
    IInterviewRepository interviews,
    TimeProvider clock,
    CancellationToken cancellationToken) =>
{
    if (!await HasValidCsrfToken(context, antiforgery))
    {
        return Results.BadRequest(new { error = "A valid CSRF token is required." });
    }

    var ownerId = GetOwnerId(context.User);
    if (ownerId is null)
    {
        return Results.Unauthorized();
    }

    if (!TryCreateImportData(request, catalog, clock.GetUtcNow(), out var import))
    {
        return Results.BadRequest(new
        {
            error = "The browser interview is invalid or its timer correction has not been confirmed.",
        });
    }

    var result = await interviews.ImportAsync(ownerId, import, cancellationToken);
    if (result.SourceChanged)
    {
        return Results.Conflict(new
        {
            error = "This browser interview changed after a previous import attempt. The earlier imported interview was not duplicated.",
        });
    }

    var imported = result.Interview
        ?? throw new InvalidOperationException("The import repository returned no interview.");
    return result.Replayed
        ? Results.Ok(imported)
        : Results.Created($"/bff/interviews/{imported.Id}", imported);
}).RequireAuthorization("CurrentAuthorizedUser");

app.MapGet("/bff/interviews/{id:guid}", async (
    Guid id,
    ClaimsPrincipal user,
    IInterviewRepository interviews,
    CancellationToken cancellationToken) =>
{
    var ownerId = GetOwnerId(user);
    if (ownerId is null)
    {
        return Results.Unauthorized();
    }

    var interview = await interviews.GetAsync(id, ownerId, cancellationToken);
    return interview is null ? Results.NotFound() : Results.Ok(interview);
}).RequireAuthorization("CurrentAuthorizedUser");

app.MapDelete("/bff/interviews/{id:guid}", async (
    Guid id,
    HttpContext context,
    IAntiforgery antiforgery,
    IInterviewRepository interviews,
    CancellationToken cancellationToken) =>
{
    if (!await HasValidCsrfToken(context, antiforgery))
    {
        return Results.BadRequest(new { error = "A valid CSRF token is required." });
    }

    var ownerId = GetOwnerId(context.User);
    if (ownerId is null)
    {
        return Results.Unauthorized();
    }

    return await interviews.DeleteAsync(id, ownerId, cancellationToken)
        ? Results.NoContent()
        : Results.NotFound();
}).RequireAuthorization("CurrentAuthorizedUser");

app.MapPost("/bff/interviews/{id:guid}/timer", async (
    Guid id,
    HttpContext context,
    SetInterviewTimerRequest request,
    IAntiforgery antiforgery,
    IInterviewRepository interviews,
    CancellationToken cancellationToken) =>
{
    if (!await HasValidCsrfToken(context, antiforgery))
    {
        return Results.BadRequest(new { error = "A valid CSRF token is required." });
    }

    if (request.Running is null)
    {
        return Results.BadRequest(new { error = "A timer state is required." });
    }

    var ownerId = GetOwnerId(context.User);
    if (ownerId is null)
    {
        return Results.Unauthorized();
    }

    var timer = await interviews.SetTimerRunningAsync(
        id,
        ownerId,
        request.Running.Value,
        cancellationToken);
    return timer is null ? Results.NotFound() : Results.Ok(timer);
}).RequireAuthorization("CurrentAuthorizedUser");

app.MapPut("/bff/interviews/{id:guid}", async (
    Guid id,
    HttpContext context,
    SaveInterviewRequest request,
    IAntiforgery antiforgery,
    InterviewCatalog catalog,
    IInterviewRepository interviews,
    CancellationToken cancellationToken) =>
{
    if (!await HasValidCsrfToken(context, antiforgery))
    {
        return Results.BadRequest(new { error = "A valid CSRF token is required." });
    }

    var ownerId = GetOwnerId(context.User);
    var candidateName = request.CandidateName?.Trim();
    var interviewerName = request.InterviewerName?.Trim() ?? string.Empty;
    if (ownerId is null)
    {
        return Results.Unauthorized();
    }

    var existing = await interviews.GetAsync(id, ownerId, cancellationToken);
    if (existing is null)
    {
        return Results.NotFound();
    }

    if (string.IsNullOrWhiteSpace(candidateName) || candidateName.Length > 200
        || interviewerName.Length > 200
        || request.ActiveItemId is null
        || !catalog.ContainsItem(existing.TemplateVersion, request.ActiveItemId)
        || request.ExpectedRevision < 1
        || request.Answers is null
        || request.Answers.Any(answer =>
            !catalog.ContainsItem(existing.TemplateVersion, answer.Key)
            || answer.Value is null
            || answer.Value.Notes is null
            || answer.Value.Score is < 1 or > 5))
    {
        return Results.BadRequest(new { error = "The interview update is invalid." });
    }

    var normalized = request with
    {
        CandidateName = candidateName,
        InterviewerName = interviewerName,
    };
    var result = await interviews.UpdateAsync(id, ownerId, normalized, cancellationToken);
    return result switch
    {
        InterviewUpdateResult.Updated => Results.NoContent(),
        InterviewUpdateResult.NotFound => Results.NotFound(),
        InterviewUpdateResult.Conflict => Results.Conflict(new
        {
            error = "This interview changed elsewhere. Your edits have not been saved.",
        }),
        _ => throw new InvalidOperationException("The interview update result is unknown."),
    };
}).RequireAuthorization("CurrentAuthorizedUser");

app.MapFallbackToFile("index.html").AllowAnonymous();

if (ownershipRepairRequested)
{
    if (Console.IsInputRedirected)
    {
        Console.Error.WriteLine("Ownership repair requires an interactive local terminal.");
        Environment.ExitCode = 2;
        return;
    }

    await using var scope = app.Services.CreateAsyncScope();
    Environment.ExitCode = await InterviewOwnershipRepairCommand.RunAsync(
        args,
        scope.ServiceProvider,
        Console.In,
        Console.Out);
    return;
}

app.Run();

static string? GetOwnerId(ClaimsPrincipal user)
{
    var subject = user.FindFirst("sub")?.Value;
    return string.IsNullOrWhiteSpace(subject) ? null : subject;
}

static async Task<bool> HasValidCsrfToken(HttpContext context, IAntiforgery antiforgery)
{
    try
    {
        await antiforgery.ValidateRequestAsync(context);
        return true;
    }
    catch (AntiforgeryValidationException)
    {
        return false;
    }
}

static bool TryCreateImportData(
    ImportInterviewRequest request,
    InterviewCatalog catalog,
    DateTimeOffset now,
    out ImportInterviewData import)
{
    import = null!;
    var candidateName = request.CandidateName?.Trim();
    var interviewerName = request.InterviewerName?.Trim();
    if (request.ImportId == Guid.Empty
        || request.SourceFingerprint is null
        || request.SourceFingerprint.Length != 64
        || request.SourceFingerprint.Any(character => !Uri.IsHexDigit(character))
        || string.IsNullOrWhiteSpace(candidateName)
        || candidateName.Length > 200
        || interviewerName is null
        || interviewerName.Length > 200
        || request.StartedAt is null
        || request.StartedAt > now
        || request.ActiveItemId is null
        || request.RemainingSeconds is not (>= 0 and <= 3600)
        || request.TimerRunning is null
        || request.PreviewedAt is null
        || request.PreviewedAt > now
        || request.Answers is null)
    {
        return false;
    }

    if (!LegacyInterviewItemMapping.TryMap(request.ActiveItemId, out var activeItemId)
        || !catalog.ContainsItem(catalog.Version, activeItemId!))
    {
        return false;
    }

    var answers = new Dictionary<string, InterviewAnswer>(StringComparer.Ordinal);
    foreach (var (legacyItemId, answer) in request.Answers)
    {
        if (!LegacyInterviewItemMapping.TryMap(legacyItemId, out var itemId)
            || !catalog.ContainsItem(catalog.Version, itemId!)
            || answer is null
            || answer.Notes is null
            || answer.Score is < 1 or > 5)
        {
            return false;
        }

        answers.Add(itemId!, answer);
    }

    var running = request.TimerRunning.Value;
    var remainingAtPreview = request.RemainingSeconds.Value;
    var timerAnchor = request.PreviewedAt.Value;
    if (running)
    {
        var timestampIsValid = request.LastTickAtMilliseconds is double milliseconds
            && double.IsFinite(milliseconds)
            && milliseconds == Math.Truncate(milliseconds)
            && milliseconds is >= -62135596800000d and <= 253402300799999d;
        DateTimeOffset? lastTick = timestampIsValid
            ? DateTimeOffset.FromUnixTimeMilliseconds((long)request.LastTickAtMilliseconds!.Value)
            : null;
        timestampIsValid = lastTick is not null && lastTick <= request.PreviewedAt;

        if (timestampIsValid)
        {
            if (request.CorrectedRemainingSeconds is not null
                || request.TimerCorrectionConfirmed is true
                || request.TimerCorrectionConfirmedAt is not null)
            {
                return false;
            }

            var elapsed = Math.Max(0, Math.Floor(
                (request.PreviewedAt.Value - lastTick!.Value).TotalSeconds));
            remainingAtPreview = Math.Max(
                0,
                remainingAtPreview - (int)Math.Min(int.MaxValue, elapsed));
        }
        else
        {
            if (request.CorrectedRemainingSeconds is not (>= 0 and <= 3600)
                || request.TimerCorrectionConfirmed is not true
                || request.TimerCorrectionConfirmedAt is null
                || request.TimerCorrectionConfirmedAt < request.PreviewedAt
                || request.TimerCorrectionConfirmedAt > now)
            {
                return false;
            }

            remainingAtPreview = request.CorrectedRemainingSeconds.Value;
            timerAnchor = request.TimerCorrectionConfirmedAt.Value;
        }
    }
    else if (request.CorrectedRemainingSeconds is not null
        || request.TimerCorrectionConfirmed is true
        || request.TimerCorrectionConfirmedAt is not null)
    {
        return false;
    }

    import = new ImportInterviewData(
        request.ImportId,
        request.SourceFingerprint.ToLowerInvariant(),
        candidateName,
        interviewerName,
        request.StartedAt.Value,
        activeItemId!,
        remainingAtPreview,
        running,
        timerAnchor,
        answers);
    return true;
}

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
    || path.Equals("/preview/", StringComparison.Ordinal)
    || (path.StartsWith("/preview/interview/", StringComparison.Ordinal)
        && Guid.TryParse(path["/preview/interview/".Length..], out _));

public partial class Program;
