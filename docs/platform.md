# Connect customer accounts with .NET

Use the [Developer Portal](https://developer.cloudprint.me/) to register an application, a public RSA key and an exact callback URI. Keep private keys, signed URLs, callback state and invitation links out of logs and client-side code.

- [Connect an existing account](#connect-an-existing-account) when customers sign in to their own CloudPrint accounts.
- [Create a managed account](#managed-accounts) to provision printing on a customer’s behalf.

Use a server-side RSA key of at least 2048 bits or sign through your KMS or HSM.

## Sign with a KMS or HSM

`DeveloperClient.FromSigner` accepts a callback bound to one registered key. The SDK builds the header and claims, including the endpoint audience, a two-minute lifetime and a fresh `jti` for every assertion. The callback receives the exact ASCII signing input and a cancellation token. Return the raw RS256 signature bytes.

This adapter is for providers that **accept a SHA-256 digest** and perform RSA PKCS#1 v1.5 signing. If your provider hashes messages itself, pass the original signing input directly to it. Hash exactly once.

```csharp
using CloudPrint;
using System.Security.Cryptography;

static class RemoteSigning
{
    public static DeveloperClient Create(string clientId, Guid keyId,
        Func<ReadOnlyMemory<byte>, CancellationToken, Task<byte[]>> signDigestAsync) =>
        DeveloperClient.FromSigner(clientId, keyId,
            (input, ct) => signDigestAsync(SHA256.HashData(input.Span), ct));
}
```

Allow concurrent signer calls and honor cancellation. A signing failure raises `CloudPrintSigningException` without provider diagnostics. Check your signing service's protected logs. CloudPrint verifies the signature against the registered public key.

## Connect an existing account

Create a fresh state with `CloudPrintCallback.CreateState()`. Store it against the authenticated tenant and pending operation before redirecting the browser. Use HTTPS for the callback. HTTP is supported for local testing only on `localhost`, `127.0.0.1` or `[::1]`.

```csharp
using CloudPrint;
using System.Security.Cryptography;

static class Consent
{
    private static readonly Permission[] Access =
        [Permission.PrintersRead, Permission.DocumentsWrite, Permission.PrintJobsWrite];

    public static Uri Start(DeveloperClient app, Uri registeredUri, string savedState) =>
        app.GetAuthorizationUrl(registeredUri, savedState, Access);

    public static async Task<AccountContext?> CompleteAsync(string appClientId, Guid keyId,
        string privateKeyPem, string rawQuery, string savedState, CancellationToken ct)
    {
        var id = CloudPrintCallback.ParseInstallation(rawQuery, savedState);
        if (id is null) return null;

        using var key = RSA.Create();
        key.ImportFromPem(privateKeyPem);
        var app = new DeveloperClient(appClientId, keyId, key);
        var installation = app.ForInstallation(id.Value, Access);
        return await installation.GetMeAsync(ct);
    }
}
```

In a server, create the application client once and keep its caller-owned RSA key alive for every derived client. Pass the original query string to the parser, including any leading `?`. Bind the saved state to the signed-in customer, expire it promptly and consume it atomically once. The helper compares state in constant time, accepts `installed` and `permissions_updated`, returns null on `cancelled`, and throws on invalid results.

Verify the returned account before saving the installation and account IDs against your tenant. For later requests, resolve both IDs from that trusted mapping and use `app.ForInstallation(installationId, permissions, expectedAccountId)`. Never select a tenant based on a browser-supplied ID alone.

## Managed Accounts

Use a stable external customer ID. Persist the exact request including the return URI, state, permissions and idempotency key before provisioning. Managed operations accept keys up to 200 visible ASCII characters without spaces. The initial operation creates the account and its first invitation.

```csharp
using CloudPrint;

static class ManagedSetup
{
    public static Task<ManagedAccount> ProvisionAsync(DeveloperClient app,
        string customerId, string customerName, Uri returnUri, string state, string key,
        CancellationToken ct) =>
        app.ManagedAccounts.CreateAsync(customerId, customerName,
            new Onboarding(returnUri, state), key,
            [Permission.PrintersRead, Permission.DocumentsWrite, Permission.PrintJobsWrite], ct);

    public static Task<IssuedInvitation> InviteAsync(DeveloperClient app,
        Guid relationshipId, Uri returnUri, string nextState, string nextKey,
        Guid? replace, CancellationToken ct) =>
        app.ManagedAccounts.CreateInvitationAsync(relationshipId,
            new Onboarding(returnUri, nextState), nextKey, "Warehouse", replace, ct);

    public static async Task<CloudPrintClient?> CompleteAsync(DeveloperClient app,
        Guid relationshipId, Guid enrollmentId, string rawQuery, string savedState,
        CancellationToken ct)
    {
        var agentId = CloudPrintCallback.ParseOnboarding(rawQuery, savedState);
        if (agentId is null) return null;

        var accounts = app.ManagedAccounts;
        var invitation = await accounts.GetInvitationAsync(relationshipId, enrollmentId, ct);
        if (invitation.Status != InvitationStatus.Claimed || invitation.AgentId != agentId)
            throw new InvalidOperationException("The computer does not match this invitation.");

        var account = await accounts.GetAsync(relationshipId, ct);
        if (!account.IsReadyToPrint || account.InstallationId is not Guid installationId)
            return null;

        return app.ForInstallation(installationId,
            [Permission.PrintersRead, Permission.DocumentsWrite, Permission.PrintJobsWrite],
            account.CloudPrintAccountId);
    }
}
```

Store `RelationshipId` for administration, `InstallationId` for printing and `AgentEnrollmentId` for the pending setup. Open the complete secret returned by `GetOnboardingUrl()` including its fragment. Never log, parse, rebuild or cache it. Apply `Cache-Control: private, no-store` to any response carrying the link.

Leave `state`, `result` and `agent_id` out of the registered return URI. Generate fresh state for each invitation. Consume it once as in the consent flow. `ParseOnboarding` returns the agent ID on `ready` and null on `expired`. A connected computer may have no printers. Check the exact invitation and refresh account health, connected agents and the printer list. If the account is still waiting for a printer, poll server resources with a delay instead of reusing callback state.

After a lost response, repeat the exact provisioning or invitation request with its original key. Each call signs a new RS256 assertion with a unique `jti`. For another computer, use a new key and state. For a replacement, set `replacesEnrollmentId` to the pending invitation ID.

Use the resulting `CloudPrintClient` to [list printers](https://github.com/cloudprint-me/cloudprint-dotnet/blob/main/README.md#list-your-printers) and [submit jobs](https://github.com/cloudprint-me/cloudprint-dotnet/blob/main/docs/printing.md).
