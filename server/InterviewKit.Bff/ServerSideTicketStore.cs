using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Caching.Distributed;

namespace InterviewKit.Bff;

public sealed class ServerSideTicketStore(
    IDistributedCache cache,
    TimeProvider timeProvider) : ITicketStore
{
    private static readonly TimeSpan AbsoluteLifetime = TimeSpan.FromHours(12);
    private const string KeyPrefix = "auth-ticket:";

    public async Task<string> StoreAsync(AuthenticationTicket ticket)
    {
        var now = timeProvider.GetUtcNow();
        ticket.Properties.IssuedUtc ??= now;
        ticket.Properties.ExpiresUtc = GetExpiry(ticket, now);
        var key = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        await WriteAsync(key, ticket);
        return key;
    }

    public async Task RenewAsync(string key, AuthenticationTicket ticket)
    {
        var now = timeProvider.GetUtcNow();
        var expiry = GetExpiry(ticket, now);
        if (expiry <= now)
        {
            await RemoveAsync(key);
            return;
        }

        ticket.Properties.ExpiresUtc = expiry;
        await WriteAsync(key, ticket);
    }

    public async Task<AuthenticationTicket?> RetrieveAsync(string key)
    {
        var serialized = await cache.GetAsync(KeyPrefix + key);
        if (serialized is null)
        {
            return null;
        }

        var ticket = TicketSerializer.Default.Deserialize(serialized);
        if (ticket?.Properties.ExpiresUtc is not { } expiry || expiry <= timeProvider.GetUtcNow())
        {
            await RemoveAsync(key);
            return null;
        }

        return ticket;
    }

    public Task RemoveAsync(string key) => cache.RemoveAsync(KeyPrefix + key);

    private static DateTimeOffset GetExpiry(AuthenticationTicket ticket, DateTimeOffset now)
    {
        var issuedAt = ticket.Properties.IssuedUtc ?? now;
        var absoluteExpiry = issuedAt + AbsoluteLifetime;
        if (ticket.Properties.ExpiresUtc is { } configuredExpiry && configuredExpiry < absoluteExpiry)
        {
            return configuredExpiry;
        }

        return absoluteExpiry;
    }

    private Task WriteAsync(string key, AuthenticationTicket ticket)
    {
        var expiry = ticket.Properties.ExpiresUtc
            ?? throw new InvalidOperationException("The authentication ticket must have an expiry.");
        var bytes = TicketSerializer.Default.Serialize(ticket);
        return cache.SetAsync(
            KeyPrefix + key,
            bytes,
            new DistributedCacheEntryOptions { AbsoluteExpiration = expiry });
    }
}
