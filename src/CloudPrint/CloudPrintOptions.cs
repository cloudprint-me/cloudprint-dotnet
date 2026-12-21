namespace CloudPrint;

/// <summary>Trusted endpoints and transport settings, captured when a client is created.</summary>
public sealed class CloudPrintOptions
{
    private const string DefaultApiOrigin = "https://public-api.cloudprint.me";

    /// <summary>Optional caller-owned client without default credentials, redirects, cookies or automatic retries.</summary>
    public HttpClient? HttpClient { get; init; }

    /// <summary>HTTPS origin for API and token requests. Routing overrides leave the developer JWT audience unchanged.</summary>
    public Uri ApiOrigin { get; init; } = new(DefaultApiOrigin);

    /// <summary>Trusted HTTPS origin for developer JWT audiences. The SDK appends the required path.
    /// Defaults to the public API origin independently of <see cref="ApiOrigin"/>.</summary>
    public Uri AudienceOrigin { get; init; } = new(DefaultApiOrigin);

    /// <summary>HTTPS origin serving the customer consent page.</summary>
    public Uri AccountOrigin { get; init; } = new("https://my.cloudprint.me");

    /// <summary>Optional correlation ID for this client's requests. Use a dedicated client per operation when setting it.</summary>
    public string? RequestId { get; init; }
}

/// <summary>One page. Pass NextCursor unchanged to the same list operation until it is null.</summary>
public sealed record Page<T>(IReadOnlyList<T> Items, string? NextCursor);
