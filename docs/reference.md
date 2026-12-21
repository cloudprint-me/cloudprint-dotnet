# .NET client reference

The SDK targets .NET 10 and uses the runtime’s HTTP, JSON, RSA and asynchronous file APIs. .NET Framework and Native AOT are unsupported.

## Operation guide

| Client | Methods |
| --- | --- |
| `CloudPrintClient` | `FromAccessToken`, `GetAccessTokenAsync`, `GetMeAsync`, `ListPrintersAsync`, `ListAgentsAsync` |
| `client.Documents` | `UploadAsync`, `UploadFileAsync` |
| `client.PrintJobs` | `CreateAsync`, `FromFileAsync`, `FromBase64Async`, `FromUrlAsync`, `GetAsync`, `ListAsync` |
| `DeveloperClient` | `FromSigner`, `GetAuthorizationUrl`, `ForInstallation`, `GetUsageAsync` (any date in a reporting month) |
| `app.ManagedAccounts` | `CreateAsync`, `GetAsync`, `ListAsync`, `SuspendAsync`, `ResumeAsync`, `CloseAsync` (permanent) |
| Invitations on `app.ManagedAccounts` | `CreateInvitationAsync`, `GetInvitationAsync`, `ListInvitationsAsync`, `RevokeInvitationAsync` |
| Computers on `app.ManagedAccounts` | `ListAgentsAsync`, `RevokeAgentAsync` |
| `DownloadsClient` | `GetReleasesAsync`, `DownloadAsync` |

### Pagination

For lazy iteration, use `EnumeratePrintersAsync`, `EnumerateAgentsAsync`, `PrintJobs.EnumerateAsync`, `ManagedAccounts.EnumerateAsync`, `ManagedAccounts.EnumerateInvitationsAsync` or `ManagedAccounts.EnumerateAgentsAsync`. Each returns an `IAsyncEnumerable<T>`. Pass `pageSize` and `cancellationToken`, or use `.WithCancellation(ct)`. Breaking out of `await foreach` stops further requests. A repeated cursor raises `CloudPrintResponseException`.

List calls return one `Page<T>` with `Items` and `NextCursor`. Use a limit from 1 to 100. Pass each cursor back unchanged until it is null. A manual call rejects a response that repeats the requested cursor. Use the async enumerators to detect longer cycles. Exact lookup with `ListAsync(externalCustomerId: customerId)` takes no cursor. Listing computers through the Print API requires `agents:read`.

## Use an existing access token

If your service manages token issuance, supply the raw Print API token without the `Bearer` prefix. This client makes no token exchange and returns the first HTTP 401 to you. Create a new client when you rotate the token. Use `GetMeAsync` for the server-reported identity. Calling `GetAccessTokenAsync` on this client throws `InvalidOperationException` because issuance metadata is unavailable.

```csharp
using CloudPrint;

static class ExistingToken
{
    public static async Task<CloudPrintClient> ConnectAsync(string token, Guid expectedAccountId, CancellationToken ct)
    {
        var client = CloudPrintClient.FromAccessToken(token);
        var context = await client.GetMeAsync(ct);
        if (context.AccountId != expectedAccountId)
            throw new InvalidOperationException("The token belongs to another account.");
        return client;
    }
}
```

## Transport, credentials and errors

Reuse clients for one credential, installation and permission set. OAuth and installation clients each own a separate in-memory token cache. Concurrent calls share renewal, which starts within 30 seconds of expiry. Omitting scopes or permissions requests the full effective set. Prefer an explicit subset.

The default transport pools connections, rotates them every five minutes and disables cookies and redirects. For [IHttpClientFactory](https://learn.microsoft.com/en-us/dotnet/core/extensions/httpclient-factory), configure a dedicated named client with redirects and cookies disabled. Use `new CloudPrintOptions { HttpClient = factory.CreateClient("cloudprint") }`. Do not add default authorization headers, body logging or automatic retries. Keep the supplied client alive for its consumers and respect the factory's handler lifetime. The SDK never disposes your client or mutates its defaults.

Set `ApiOrigin`, `AccountOrigin` and `AudienceOrigin` only from trusted configuration. Never accept these addresses from end users. A gateway configured through `ApiOrigin` receives the JWTs and access tokens sent through it.

Changing `ApiOrigin` affects HTTP routing only. The developer JWT `aud` defaults to `https://public-api.cloudprint.me` plus the Partner API or installation token path. For a separate environment, set `AudienceOrigin` to its trusted HTTPS origin and use its corresponding keys. The SDK appends the path.

Pass a cancellation token with an overall deadline, especially for downloads where the HTTP timeout covers only the response headers. A rejected SDK-issued Print API token triggers at most one renewal and replay with the same body and key. Non-seekable uploads, token issuance and management requests have no automatic replay.

```csharp
using CloudPrint;

static class JobStatus
{
    public static async Task<PrintJob> ReadAsync(CloudPrintClient client, Guid jobId, CancellationToken ct)
    {
        try
        {
            return await client.PrintJobs.GetAsync(jobId, ct);
        }
        catch (CloudPrintApiException error)
        {
            Console.Error.WriteLine($"{(int)error.StatusCode} {error.ErrorCode ?? error.Error} " +
                $"request={error.RequestId} retry={error.RetryAfter}");
            throw;
        }
    }
}
```

Branch on status and machine-readable codes. Honor `RetryAfter` on 429. Use bounded backoff on 503. Investigate 409 conflicts and correct 422 input before resubmitting. A `CloudPrintTransportException`, cancellation or an invalid success response (`CloudPrintResponseException`) can leave a write's outcome unknown. Retain the original key and input. SDK errors derive from `CloudPrintException`. Cancellation uses `OperationCanceledException`. Local argument and file errors use standard .NET exceptions.

## Public installers

```csharp
using CloudPrint;
using System.Security.Cryptography;

static class Installers
{
    public static async Task DownloadAsync(DownloadsClient downloads, AgentInstaller installer,
        string newPath, CancellationToken ct)
    {
        await using var file = new FileStream(newPath, FileMode.CreateNew,
            FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.Asynchronous);
        await downloads.DownloadAsync(installer.Filename, file, ct);
        file.Position = 0;
        var hash = await SHA256.HashDataAsync(file, ct);
        if (file.Length != installer.SizeBytes ||
            !Convert.ToHexString(hash).Equals(installer.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Installer verification failed.");
    }
}
```

Create `new DownloadsClient()`, call `GetReleasesAsync(ct)` and choose an installer from a release by platform, architecture and format. The download streams into a caller-owned writable destination. Use a trusted temporary path, discard partial files after errors and verify the digest before use. No credentials are required.
