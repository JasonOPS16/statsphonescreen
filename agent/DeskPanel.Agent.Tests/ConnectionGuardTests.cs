using DeskPanel.Agent.Server;

namespace DeskPanel.Agent.Tests;

/// <summary>
/// These rules are what stands between the machine's telemetry and anything else running on
/// the PC or on the phone, so each one is pinned down rather than assumed.
/// </summary>
public class ConnectionGuardTests
{
    private const string Token = "s3cret-token-value";
    private const string Auth = "Bearer " + Token;

    [Fact]
    public void Allows_a_native_client_with_the_right_token()
    {
        Assert.Equal(
            GuardVerdict.Allow,
            ConnectionGuard.Check(Auth, "127.0.0.1:8765", origin: null, Token));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Bearer")]
    [InlineData("Bearer ")]
    [InlineData("Basic " + Token)]
    [InlineData("Bearer wrong-token")]
    [InlineData("Bearer s3cret-token-valu")]   // prefix of the real token
    [InlineData("Bearer s3cret-token-values")] // real token plus a character
    public void Rejects_a_bad_or_missing_token_as_unauthorized(string? authorization)
    {
        Assert.Equal(
            GuardVerdict.Unauthorized,
            ConnectionGuard.Check(authorization, "127.0.0.1:8765", origin: null, Token));
    }

    [Theory]
    [InlineData("http://localhost")]
    [InlineData("https://evil.example")]
    [InlineData("null")]
    public void Rejects_any_browser_origin_even_with_a_valid_token(string origin)
    {
        // Browsers do not apply CORS to WebSockets, so a page open on the PC could otherwise
        // reach the agent. A native client never sends Origin, so this costs it nothing.
        Assert.Equal(
            GuardVerdict.Forbidden,
            ConnectionGuard.Check(Auth, "127.0.0.1:8765", origin, Token));
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("127.0.0.1:8765")]
    [InlineData("localhost")]
    [InlineData("LOCALHOST:8765")]
    [InlineData("[::1]:8765")]
    public void Accepts_loopback_hosts(string host)
    {
        Assert.True(ConnectionGuard.IsLoopbackHost(host));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("192.168.1.10:8765")]
    [InlineData("deskpanel.example")]
    [InlineData("127.0.0.1.evil.example")]
    [InlineData("localhost.evil.example")]
    [InlineData("::1")]            // bare IPv6 literal is not valid in a Host header
    [InlineData("[::1")]           // unterminated bracket
    public void Rejects_non_loopback_hosts(string? host)
    {
        Assert.False(ConnectionGuard.IsLoopbackHost(host));
    }

    [Fact]
    public void Rejects_a_non_loopback_host_as_forbidden_even_with_a_valid_token()
    {
        Assert.Equal(
            GuardVerdict.Forbidden,
            ConnectionGuard.Check(Auth, "192.168.1.10:8765", origin: null, Token));
    }

    [Fact]
    public void Checks_origin_before_the_token_so_a_browser_cannot_probe_for_one()
    {
        // A browser with no token should look the same as a browser with a wrong one.
        Assert.Equal(
            GuardVerdict.Forbidden,
            ConnectionGuard.Check(null, "127.0.0.1:8765", "https://evil.example", Token));
    }
}
