using System.Net;
using InterviewKit.Bff;
using Microsoft.AspNetCore.Http;

namespace InterviewKit.Bff.Tests;

public sealed class LoopbackOnlyTests
{
    [Fact]
    public async Task MiddlewareRejectsNonLoopbackPeerBeforeCallingNext()
    {
        var nextCalled = false;
        var middleware = new LoopbackOnlyMiddleware(_ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("192.0.2.1");

        await middleware.InvokeAsync(context);

        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
        Assert.False(nextCalled);
    }

    [Fact]
    public void RejectsUnknownPeerAddress()
    {
        Assert.False(LoopbackOnly.Allows(null));
    }

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("::1", true)]
    [InlineData("::ffff:127.0.0.1", true)]
    [InlineData("192.0.2.1", false)]
    [InlineData("2001:db8::1", false)]
    public void AllowsOnlyLoopbackPeers(string address, bool expected)
    {
        Assert.Equal(expected, LoopbackOnly.Allows(IPAddress.Parse(address)));
    }
}
