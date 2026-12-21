using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CloudPrint;

/// <summary>Sign the supplied ASCII JWT signing input with SHA-256 and RSA PKCS#1 v1.5.
/// Return raw signature bytes. The signer must support concurrent requests.</summary>
public delegate Task<byte[]> Rs256Signer(ReadOnlyMemory<byte> signingInput, CancellationToken cancellationToken);

/// <summary>Developer Application operations. Application assertions never serve as Print API tokens.</summary>
public sealed class DeveloperClient
{
    private readonly CloudPrintOptions _options;
    private readonly string _clientId;
    private readonly string _header;
    private readonly Rs256Signer _signer;
    private readonly string _audienceOrigin;
    private readonly Api _partner;

    /// <summary>Supply the registered key ID and a caller-owned RSA private key. Keep it alive for all derived clients.</summary>
    public DeveloperClient(string clientId, Guid keyId, RSA privateKey, CloudPrintOptions? options = null)
        : this(clientId, keyId, LocalSigner(privateKey), options) { }

    /// <summary>Use an external RS256 signer bound to the registered key. The SDK creates each assertion.</summary>
    public static DeveloperClient FromSigner(string clientId, Guid keyId, Rs256Signer signer, CloudPrintOptions? options = null) =>
        new(clientId, keyId, signer, options);

    private DeveloperClient(string clientId, Guid keyId, Rs256Signer signer, CloudPrintOptions? options)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(clientId);
        ArgumentNullException.ThrowIfNull(signer);
        _clientId = clientId;
        _signer = signer;
        _header = Encode(new { alg = "RS256", kid = Guard.Id(keyId) });
        _options = options ?? new();
        _audienceOrigin = Guard.Origin(_options.AudienceOrigin);
        _partner = new Api(_options, ct => SignAsync("/partner-api/v1", ct));
        ManagedAccounts = new(_partner);
    }

    /// <summary>Provision customers and manage invitations, access and connected computers.</summary>
    public ManagedAccountsClient ManagedAccounts { get; }

    /// <summary>Build a browser consent URL for an exact registered callback and fresh, session-bound state.</summary>
    public Uri GetAuthorizationUrl(Uri redirectUri, string state, IEnumerable<Permission> permissions)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        var scope = Permissions.Scope(Permissions.Snapshot(permissions)!);
        var redirect = CloudPrintCallback.RegisteredUri(redirectUri, "state", "installation_id", "setup_action");
        CloudPrintCallback.ValidateState(state, 1024);
        return new Uri(Guard.Origin(_options.AccountOrigin) + "/app/installations/new?client_id=" +
            Uri.EscapeDataString(_clientId) + "&redirect_uri=" + Uri.EscapeDataString(redirect) +
            "&state=" + Uri.EscapeDataString(state) + "&permissions=" + Uri.EscapeDataString(scope));
    }

    /// <summary>Create an isolated print client for a trusted tenant mapping. Pin the account ID when known.</summary>
    public CloudPrintClient ForInstallation(Guid installationId, IEnumerable<Permission>? permissions = null,
        Guid? expectedAccountId = null)
    {
        if (expectedAccountId.HasValue)
            Guard.Id(expectedAccountId.Value);
        var path = Routes.IssueInstallationAccessToken(installationId);
        var api = new Api(_options, ct => SignAsync(path, ct));
        var tokens = TokenSource.Installation(api, path, installationId, Permissions.Snapshot(permissions), expectedAccountId);
        return new(_options, tokens, installationId);
    }

    /// <summary>Read monthly usage. Any date in the selected month is accepted. Omit for the current period.</summary>
    public Task<Usage> GetUsageAsync(DateOnly? month = null, CancellationToken cancellationToken = default)
    {
        var query = month.HasValue ? "?period=" + month.Value.ToString("yyyy-MM", CultureInfo.InvariantCulture) : "";
        return _partner.ReadAsync<Usage>(new(HttpMethod.Get, Routes.GetPartnerUsage + query), cancellationToken);
    }

    private static Rs256Signer LocalSigner(RSA privateKey)
    {
        ArgumentNullException.ThrowIfNull(privateKey);
        if (privateKey.KeySize < 2048)
            throw new ArgumentException("Use an RSA key of at least 2048 bits.", nameof(privateKey));
        var gate = new Lock();
        return (input, ct) =>
        {
            lock (gate)
            {
                ct.ThrowIfCancellationRequested();
                return Task.FromResult(privateKey.SignData(input.Span, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
            }
        };
    }

    private async Task<string> SignAsync(string path, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var expiresAt = now + 120;
        var payload = Encode(new
        {
            iss = _clientId,
            sub = _clientId,
            aud = _audienceOrigin + path,
            iat = now,
            exp = expiresAt,
            jti = Guid.NewGuid()
        });
        var input = _header + "." + payload;
        byte[] signature;
        try
        {
            signature = await _signer(Encoding.ASCII.GetBytes(input), ct).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // A provider exception may contain a key identifier, credentials or signing input.
            ct.ThrowIfCancellationRequested();
            throw new CloudPrintSigningException(_options.RequestId);
        }
        ct.ThrowIfCancellationRequested();
        if (signature is not { Length: >= 256 } || DateTimeOffset.UtcNow.ToUnixTimeSeconds() >= expiresAt)
            throw new CloudPrintSigningException(_options.RequestId);
        return input + "." + Base64Url.EncodeToString(signature);
    }

    private static string Encode(object value) => Base64Url.EncodeToString(JsonSerializer.SerializeToUtf8Bytes(value));
}
