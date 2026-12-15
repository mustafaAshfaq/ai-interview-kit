using InterviewKit.Bff;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection;

namespace InterviewKit.Bff.Tests;

public sealed class ServerSideTicketStoreTests
{
    [Fact]
    public async Task StoresTokensBehindAnOpaqueServerSideKey()
    {
        var now = DateTimeOffset.UtcNow;
        var cache = CreateCache();
        var store = new ServerSideTicketStore(cache, new FixedTimeProvider(now));
        var properties = new AuthenticationProperties { IssuedUtc = now };
        properties.StoreTokens([
            new AuthenticationToken { Name = "access_token", Value = "access-token-secret" },
            new AuthenticationToken { Name = "refresh_token", Value = "refresh-token-secret" },
        ]);
        var ticket = new AuthenticationTicket(
            new System.Security.Claims.ClaimsPrincipal(),
            properties,
            "Cookies");

        var key = await store.StoreAsync(ticket);
        var storedTicket = await store.RetrieveAsync(key);

        Assert.DoesNotContain("access-token-secret", key, StringComparison.Ordinal);
        Assert.DoesNotContain("refresh-token-secret", key, StringComparison.Ordinal);
        Assert.Equal("access-token-secret", storedTicket?.Properties.GetTokenValue("access_token"));
        Assert.Equal("refresh-token-secret", storedTicket?.Properties.GetTokenValue("refresh_token"));
        Assert.Equal(
            DateTimeOffset.FromUnixTimeSeconds(now.AddHours(12).ToUnixTimeSeconds()),
            storedTicket?.Properties.ExpiresUtc);
    }

    [Fact]
    public async Task TicketExpiresAtTwelveHoursEvenIfRenewed()
    {
        var time = new FixedTimeProvider(DateTimeOffset.UtcNow);
        var store = new ServerSideTicketStore(CreateCache(), time);
        var ticket = new AuthenticationTicket(
            new System.Security.Claims.ClaimsPrincipal(),
            new AuthenticationProperties { IssuedUtc = time.GetUtcNow() },
            "Cookies");
        var key = await store.StoreAsync(ticket);

        time.Advance(TimeSpan.FromHours(11));
        await store.RenewAsync(key, ticket);
        Assert.NotNull(ticket.Properties.ExpiresUtc);
        Assert.Equal(
            DateTimeOffset.FromUnixTimeSeconds(time.GetUtcNow().AddHours(1).ToUnixTimeSeconds()),
            DateTimeOffset.FromUnixTimeSeconds(ticket.Properties.ExpiresUtc.Value.ToUnixTimeSeconds()));

        time.Advance(TimeSpan.FromHours(1));
        Assert.Null(await store.RetrieveAsync(key));
    }

    private static IDistributedCache CreateCache()
    {
        var services = new ServiceCollection();
        services.AddDistributedMemoryCache();
        return services.BuildServiceProvider().GetRequiredService<IDistributedCache>();
    }

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset current = now;
        public override DateTimeOffset GetUtcNow() => current;
        public void Advance(TimeSpan amount) => current += amount;
    }
}
