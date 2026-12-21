namespace CloudPrint;

/// <summary>Print API for one account or installation. Reuse across concurrent requests for that identity.</summary>
public sealed class CloudPrintClient
{
    private readonly Api _api;
    private readonly TokenSource? _tokens;
    private readonly Guid? _clientId;
    private readonly Guid? _installationId;

    /// <summary>Use an Account API Client ID and secret. Omit scopes to request the full granted set.</summary>
    public CloudPrintClient(Guid clientId, string clientSecret, IEnumerable<Permission>? scopes = null,
        CloudPrintOptions? options = null)
        : this(options ?? new(), TokenSource.Account(new Api(options ?? new()), clientId, clientSecret,
            Permissions.Snapshot(scopes)), null)
    {
        _clientId = clientId;
    }

    internal CloudPrintClient(CloudPrintOptions options, TokenSource tokens, Guid? installationId)
        : this(new Api(options, tokens: tokens))
    {
        _tokens = tokens;
        _installationId = installationId;
    }

    /// <summary>Use a raw Print API access token without a Bearer prefix. No token exchange or 401 replay occurs.</summary>
    public static CloudPrintClient FromAccessToken(string accessToken, CloudPrintOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(accessToken);
        if (!Guard.IsBearerToken(accessToken))
            throw new ArgumentException("Supply the raw access token without a Bearer prefix.", nameof(accessToken));
        return new CloudPrintClient(new Api(options ?? new(), _ => Task.FromResult(accessToken)));
    }

    private CloudPrintClient(Api api)
    {
        _api = api;
        Documents = new(api);
        PrintJobs = new(api);
    }

    /// <summary>Upload reusable documents.</summary>
    public DocumentsClient Documents { get; }

    /// <summary>Create, retrieve and list jobs.</summary>
    public PrintJobsClient PrintJobs { get; }

    /// <summary>Get a cached or freshly issued token. Ordinary print operations do this automatically.</summary>
    /// <exception cref="InvalidOperationException">A supplied access token has no issuance metadata.</exception>
    public Task<AccessToken> GetAccessTokenAsync(CancellationToken cancellationToken = default) =>
        _tokens?.GetAsync(cancellationToken) ??
        throw new InvalidOperationException("A client created from an access token cannot issue tokens.");

    /// <summary>Identify the account, authorization mode and effective permissions.</summary>
    public Task<AccountContext> GetMeAsync(CancellationToken cancellationToken = default) =>
        _api.ReadAsync<AccountContext>(new(HttpMethod.Get, Routes.GetApiClientContext), cancellationToken, MatchesIdentity);

    private bool MatchesIdentity(AccountContext context)
    {
        if (context.AccountId == Guid.Empty || (_tokens != null && context.InstallationId != _installationId))
            return false;
        return context.AuthorizationMode switch
        {
            AuthorizationMode.AppInstallation => context.InstallationId is Guid id && id != Guid.Empty &&
                context.ApplicationId is Guid app && app != Guid.Empty && context.Permissions is { Count: > 0 } &&
                (_tokens == null || context.AccountId == _tokens.AccountId),
            AuthorizationMode.ClientCredentials => context.InstallationId == null && context.Scopes != null &&
                context.ClientAppId is Guid client && client != Guid.Empty && (_tokens == null || client == _clientId),
            _ => false
        };
    }

    /// <summary>List one page of connected computers.</summary>
    public Task<Page<Agent>> ListAgentsAsync(int limit = 50, string? cursor = null,
        CancellationToken cancellationToken = default) =>
        Agents(limit).ReadAsync(cursor, cancellationToken);

    /// <summary>List one page of printers with their capabilities and queue status.</summary>
    public Task<Page<Printer>> ListPrintersAsync(int limit = 100, string? cursor = null,
        CancellationToken cancellationToken = default) =>
        Printers(limit).ReadAsync(cursor, cancellationToken);

    private PageQuery<Agent> Agents(int limit) =>
        new(_api, "agents", cursor => Routes.ListAgents + Guard.Page(limit, cursor));

    private PageQuery<Printer> Printers(int limit) =>
        new(_api, "printers", cursor => Routes.ListPrinters + Guard.Page(limit, cursor),
            page => page.Items.All(printer => HasValidCapabilities(printer.Capabilities)));

    // System.Text.Json enforces nullability on properties, but not on collection elements.
    private static bool HasValidCapabilities(PrinterCapabilities capabilities) =>
        capabilities.SupportedMediaSizes.All(size => size != null) &&
        capabilities.SupportedFeedTypes.All(feed => feed != null) &&
        capabilities.LanguageProfiles.All(profile => profile != null &&
            profile.SupportedCommands.All(command => command != null) &&
            profile.CompressionModes.All(mode => mode != null));

    /// <summary>Enumerate connected computers, fetching one page at a time.</summary>
    public IAsyncEnumerable<Agent> EnumerateAgentsAsync(int pageSize = 50, CancellationToken cancellationToken = default) =>
        Agents(pageSize).EnumerateAsync(cancellationToken);

    /// <summary>Enumerate printers, fetching one page at a time.</summary>
    public IAsyncEnumerable<Printer> EnumeratePrintersAsync(int pageSize = 100, CancellationToken cancellationToken = default) =>
        Printers(pageSize).EnumerateAsync(cancellationToken);
}
