using System.Net;
using InterviewKit.Bff;

namespace InterviewKit.Bff.Tests;

public sealed class LoopbackOnlyTests
{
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
