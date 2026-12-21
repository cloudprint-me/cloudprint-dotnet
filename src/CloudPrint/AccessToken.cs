using System.Text.Json;

namespace CloudPrint;

/// <summary>A short-lived Print API credential. Never log the result of GetValue().</summary>
public sealed class AccessToken
{
    private readonly string _value;

    internal AccessToken(string value, DateTimeOffset expiresAt, Permission[] permissions,
        Guid? installationId = null, Guid? accountId = null)
    {
        _value = value;
        ExpiresAt = expiresAt;
        Permissions = Array.AsReadOnly(permissions);
        InstallationId = installationId;
        AccountId = accountId;
    }

    /// <summary>Conservative expiration estimate based on the time the request started.</summary>
    public DateTimeOffset ExpiresAt { get; }
    /// <summary>Actual permissions or OAuth scopes returned by the service.</summary>
    public IReadOnlyList<Permission> Permissions { get; }
    /// <summary>Installation identity for installation tokens only.</summary>
    public Guid? InstallationId { get; }
    /// <summary>Customer account for installation tokens only.</summary>
    public Guid? AccountId { get; }
    /// <summary>Explicitly access the secret bearer token for use outside this client.</summary>
    public string GetValue() => _value;
}

internal static class Permissions
{
    internal static Permission[]? Snapshot(IEnumerable<Permission>? values)
    {
        if (values == null)
            return null;
        var copy = values.Distinct().Order().ToArray();
        if (copy.Length == 0 || !copy.All(Enum.IsDefined))
            throw new ArgumentException("Supply at least one valid permission, or omit the list.", nameof(values));
        return copy;
    }

    internal static string Scope(Permission[] values) =>
        string.Join(' ', values.Select(ApiEnum<Permission>.Name));
}

// A cache belongs to one immutable credential, endpoint, installation and permission set.
internal sealed class TokenSource(Func<Guid?, CancellationToken, Task<AccessToken>> issue, Guid? accountId = null)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private AccessToken? _current;
    internal Guid? AccountId { get; private set; } = accountId;

    internal async Task<AccessToken> GetAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var token = Volatile.Read(ref _current);
            if (token != null && token.ExpiresAt > DateTimeOffset.UtcNow.AddSeconds(30))
                return token;

            token = await issue(AccountId, ct).ConfigureAwait(false);
            AccountId ??= token.AccountId;
            Volatile.Write(ref _current, token);
            return token;
        }
        finally
        {
            _gate.Release();
        }
    }

    // A delayed 401 must never discard a newer token from another request.
    internal void Reject(AccessToken rejected) => Interlocked.CompareExchange(ref _current, null, rejected);

    internal static TokenSource Account(Api api, Guid clientId, string secret, Permission[]? scopes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);
        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = Guard.Id(clientId).ToString("D"),
            ["client_secret"] = secret
        };
        if (scopes != null)
            form["scope"] = Permissions.Scope(scopes);

        var call = new Call(HttpMethod.Post, Routes.IssueOAuthToken, () => new FormUrlEncodedContent(form));
        return new((_, ct) =>
        {
            var start = DateTimeOffset.UtcNow;
            return api.ReadAsync(call, root =>
            {
                var response = root.Deserialize<OAuthResponse>(Api.Json) ?? throw new JsonException();
                var granted = response.Scope.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Select(ApiEnum<Permission>.Parse).ToArray();
                Validate(response.AccessToken, response.TokenType, response.ExpiresIn, granted, scopes);
                return new AccessToken(response.AccessToken, start.AddSeconds(response.ExpiresIn), granted);
            }, ct);
        });
    }

    internal static TokenSource Installation(Api api, string path, Guid installationId, Permission[]? permissions,
        Guid? expectedAccountId)
    {
        var call = Call.Post(path, new { permissions });
        return new((pinnedId, ct) =>
        {
            var start = DateTimeOffset.UtcNow;
            return api.ReadAsync(call, root =>
            {
                var response = root.Deserialize<InstallationResponse>(Api.Json) ?? throw new JsonException();
                Validate(response.AccessToken, response.TokenType, response.ExpiresIn, response.Permissions, permissions);
                if (response.InstallationId != installationId || response.AccountId == Guid.Empty ||
                    response.Permissions.Length == 0 || (pinnedId.HasValue && response.AccountId != pinnedId))
                    throw new JsonException();
                return new AccessToken(response.AccessToken, start.AddSeconds(response.ExpiresIn),
                    response.Permissions, installationId, response.AccountId);
            }, ct);
        }, expectedAccountId);
    }

    private static void Validate(string value, string type, int seconds, Permission[] granted, Permission[]? requested)
    {
        if (!Guard.IsBearerToken(value) || seconds < 1 ||
            !string.Equals(type, "Bearer", StringComparison.OrdinalIgnoreCase) ||
            granted.Distinct().Count() != granted.Length ||
            (requested != null && !requested.ToHashSet().SetEquals(granted)))
            throw new JsonException();
    }

    private sealed record OAuthResponse(string AccessToken, string TokenType, int ExpiresIn, string Scope);
    private sealed record InstallationResponse(string AccessToken, string TokenType, int ExpiresIn,
        Permission[] Permissions, Guid AccountId, Guid InstallationId);
}
