using DeskPanel.Agent.Config;

namespace DeskPanel.Agent.Server;

public enum GuardVerdict
{
    Allow,

    /// <summary>Missing or wrong token. Fatal for the client: retrying will not help.</summary>
    Unauthorized,

    /// <summary>Non-loopback Host, or a browser Origin. The caller is not a DeskPanel app.</summary>
    Forbidden,
}

/// <summary>
/// Decides whether a connection may proceed, before the WebSocket handshake.
///
/// Written against plain header values rather than an <c>HttpContext</c> so the rules can be
/// tested directly — these are the checks standing between the machine's telemetry and
/// anything else running on the PC or the phone.
/// </summary>
public static class ConnectionGuard
{
    private static readonly string[] LoopbackHosts = ["127.0.0.1", "localhost", "[::1]", "::1"];

    public static GuardVerdict Check(string? authorization, string? host, string? origin, string expectedToken)
    {
        // Any Origin at all means a browser sent this. A native app never sets one, so this
        // costs a legitimate client nothing and shuts out the case the token exists for:
        // browsers do not apply CORS to WebSocket connections, so any page open on the PC
        // could otherwise reach ws://127.0.0.1:8765.
        if (!string.IsNullOrEmpty(origin))
        {
            return GuardVerdict.Forbidden;
        }

        if (!IsLoopbackHost(host))
        {
            return GuardVerdict.Forbidden;
        }

        string? presented = ExtractBearer(authorization);
        if (presented is null || !TokenStore.Matches(expectedToken, presented))
        {
            return GuardVerdict.Unauthorized;
        }

        return GuardVerdict.Allow;
    }

    /// <summary>
    /// The Host header must name a loopback address. The agent only binds 127.0.0.1, but a
    /// request carrying someone else's Host indicates it was proxied or rebound rather than
    /// dialled directly, which is not how the app connects.
    /// </summary>
    public static bool IsLoopbackHost(string? host)
    {
        if (string.IsNullOrEmpty(host))
        {
            return false;
        }

        string name = host;

        // Strip the port, taking care not to split an IPv6 literal on its own colons.
        if (name.StartsWith('['))
        {
            int close = name.IndexOf(']');
            if (close < 0)
            {
                return false;
            }

            name = name[..(close + 1)];
        }
        else
        {
            int colon = name.IndexOf(':');
            if (colon >= 0)
            {
                // More than one colon without brackets is a bare IPv6 literal, which is not
                // valid in a Host header.
                if (name.IndexOf(':', colon + 1) >= 0)
                {
                    return false;
                }

                name = name[..colon];
            }
        }

        return LoopbackHosts.Contains(name, StringComparer.OrdinalIgnoreCase);
    }

    private static string? ExtractBearer(string? authorization)
    {
        const string prefix = "Bearer ";
        if (string.IsNullOrEmpty(authorization) ||
            !authorization.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string token = authorization[prefix.Length..].Trim();
        return token.Length == 0 ? null : token;
    }
}
