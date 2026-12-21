using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace CloudPrint;

/// <summary>Exact registered browser return URI and opaque, single-use state for one invitation.</summary>
public sealed class Onboarding
{
    internal object Payload { get; }

    /// <summary>Persist both values before provisioning. Repeat them unchanged on an idempotent retry.</summary>
    public Onboarding(Uri returnUri, string state)
    {
        CloudPrintCallback.ValidateState(state, 512);
        Payload = new { returnUri = CloudPrintCallback.RegisteredUri(returnUri, "state", "result", "agent_id"), state };
    }
}

/// <summary>Browser return helpers. The caller must bind state to an authenticated session and consume it once.</summary>
public static class CloudPrintCallback
{
    /// <summary>Generate 256 bits of random state suitable for either flow.</summary>
    public static string CreateState() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    /// <summary>Validate the raw query (with or without '?'). Return the installation ID, or null on cancellation.</summary>
    public static Guid? ParseInstallation(string query, string expectedState)
    {
        var values = Verify(query, expectedState, 1024);
        return values.GetValueOrDefault("setup_action") switch
        {
            "installed" or "permissions_updated" => Id(values.GetValueOrDefault("installation_id")),
            "cancelled" when !values.ContainsKey("installation_id") => null,
            _ => throw new ArgumentException("Invalid installation result.", nameof(query))
        };
    }

    /// <summary>Return the connected agent ID, or null on expiry. Verify the invitation and account on the server.</summary>
    public static Guid? ParseOnboarding(string query, string expectedState)
    {
        var values = Verify(query, expectedState, 512);
        return values.GetValueOrDefault("result") switch
        {
            "ready" => Id(values.GetValueOrDefault("agent_id")),
            "expired" when !values.ContainsKey("agent_id") => null,
            _ => throw new ArgumentException("Invalid onboarding result.", nameof(query))
        };
    }

    internal static string RegisteredUri(Uri uri, params string[] reserved)
    {
        ArgumentNullException.ThrowIfNull(uri);
        if (!uri.IsAbsoluteUri || !uri.IsWellFormedOriginalString() || uri.UserInfo.Length > 0 ||
            uri.Fragment.Length > 0 || uri.OriginalString.Contains('*') ||
            Encoding.UTF8.GetByteCount(uri.OriginalString) > 2048 ||
            (uri.Scheme != "https" && !IsLoopbackCallback(uri)))
            throw new ArgumentException("Use an exact registered callback without credentials, wildcards or a fragment.", nameof(uri));
        if (Parameters(uri.Query).Any(p => reserved.Contains(QueryKey(p.Key))))
            throw new ArgumentException("The callback already contains a reserved parameter.", nameof(uri));
        return uri.OriginalString;
    }

    // Uri.Host expands abbreviated addresses such as 127.1. The server checks the original host.
    private static bool IsLoopbackCallback(Uri uri) =>
        uri.Scheme == "http" && uri.Host is ("localhost" or "127.0.0.1" or "[::1]") &&
        uri.OriginalString.StartsWith("http://" + uri.Host, StringComparison.OrdinalIgnoreCase);

    // PHP's parse_str treats state[] as state and agent.id as agent_id.
    private static string QueryKey(string key) =>
        key.Split('[', 2)[0].TrimStart(' ').Replace('.', '_').Replace(' ', '_');

    internal static void ValidateState(string state, int max)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(state);
        if (Encoding.UTF8.GetByteCount(state) > max || state.Any(c => c is < ' ' or (char)127) ||
            (max == 1024 && state.Trim() != state))
            throw new ArgumentException("Invalid callback state.", nameof(state));
    }

    private static Dictionary<string, string> Verify(string query, string expected, int max)
    {
        ArgumentNullException.ThrowIfNull(query);
        ValidateState(expected, max);
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, value) in Parameters(query))
        {
            if (key is "state" or "setup_action" or "installation_id" or "result" or "agent_id" &&
                !values.TryAdd(key, value))
                throw new ArgumentException("Duplicate callback parameter.", nameof(query));
        }
        if (!values.TryGetValue("state", out var state) ||
            !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(state)))
            throw new ArgumentException("Invalid callback state.", nameof(query));
        return values;
    }

    private static IEnumerable<KeyValuePair<string, string>> Parameters(string query)
    {
        foreach (var pair in (query.StartsWith('?') ? query[1..] : query).Split('&'))
        {
            var parts = pair.Split('=', 2);
            yield return new(WebUtility.UrlDecode(parts[0]), parts.Length == 1 ? "" : WebUtility.UrlDecode(parts[1]));
        }
    }

    private static Guid Id(string? value) =>
        value?.Length == 36 && Guid.TryParseExact(value, "D", out var id) && id != Guid.Empty
            ? id : throw new ArgumentException("Missing or invalid callback ID.");
}
