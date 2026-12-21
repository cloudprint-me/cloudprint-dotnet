namespace CloudPrint;

/// <summary>Public CloudPrint installer downloads. No account or credentials are required.</summary>
public sealed class DownloadsClient
{
    private readonly Api _api;

    /// <summary>Create a public download client. Supply only a credential-free transport.</summary>
    public DownloadsClient(CloudPrintOptions? options = null) => _api = new Api(options ?? new());

    /// <summary>Fetch the release catalog with filenames, lengths and SHA-256 digests.</summary>
    public Task<AgentReleaseCatalog> GetReleasesAsync(CancellationToken cancellationToken = default) =>
        _api.ReadAsync<AgentReleaseCatalog>(new(HttpMethod.Get, Routes.ListPublicAgentReleases), cancellationToken,
            catalog => catalog.Releases.All(release => release != null && release.Installers.All(file => file != null)));

    /// <summary>Stream a catalog file into an open caller-owned destination. Discard partial output on failure.</summary>
    public Task DownloadAsync(string filename, Stream destination, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        if (!destination.CanWrite)
            throw new ArgumentException("The destination must be writable.", nameof(destination));
        return _api.DownloadAsync(Routes.DownloadPublicAgentInstaller(filename),
            destination, cancellationToken);
    }
}
