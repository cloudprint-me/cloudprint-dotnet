[![CloudPrint](https://avatars.githubusercontent.com/u/371774525?s=56&v=4)](https://cloudprint.me/)

# CloudPrint SDK for .NET

[![NuGet](https://img.shields.io/nuget/v/CloudPrint)](https://www.nuget.org/packages/CloudPrint/)
[![.NET 10+](https://img.shields.io/badge/.NET-10%2B-512BD4)](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)
[![CI](https://github.com/cloudprint-me/cloudprint-dotnet/actions/workflows/ci.yml/badge.svg?branch=main&event=push)](https://github.com/cloudprint-me/cloudprint-dotnet/actions/workflows/ci.yml?query=branch%3Amain)
[![Coverage 99.5%](https://img.shields.io/badge/coverage-99.5%25-blue)](https://github.com/cloudprint-me/cloudprint-dotnet/actions/workflows/ci.yml?query=branch%3Amain)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](https://github.com/cloudprint-me/cloudprint-dotnet/blob/main/LICENSE)

Print PDFs, labels and receipts from C# and .NET. Discover printers, track print jobs and manage customer accounts with CloudPrint.

[Documentation](https://cloudprint.me/docs/) · [API Reference](https://cloudprint.me/docs/api/v1/) · [Examples](https://github.com/cloudprint-me/cloudprint-dotnet/tree/main/examples)

## Install

The SDK targets .NET 10 and has no runtime NuGet dependencies. Run this command in your project directory.

```sh
dotnet add package CloudPrint
```

## Getting started

[Connect a printer](https://cloudprint.me/docs/getting-started/) using [CloudPrint Agent](https://cloudprint.me/download-agent/). Create an [Account API Client](https://cloudprint.me/docs/api/authentication/) in your [CloudPrint account](https://my.cloudprint.me/). Set `CLOUDPRINT_CLIENT_ID` and `CLOUDPRINT_CLIENT_SECRET` on your server. Keep both out of source control and logs.

Grant only the scopes your application needs.

| Scope | Purpose |
| --- | --- |
| `printers:read` | List printers and inspect their capabilities |
| `documents:write` | Upload a document or include one in a print request |
| `print_jobs:write` | Submit print jobs |
| `print_jobs:read` | Check job status |

## Usage

### List your printers

Start with `printers:read`. In a .NET console app, replace `Program.cs` with the following code and run `dotnet run`. It reads the printer list one page at a time without submitting a job.

```csharp
using CloudPrint;

static string Required(string name) =>
    Environment.GetEnvironmentVariable(name) ?? throw new InvalidOperationException($"Set {name}.");

var client = new CloudPrintClient(
    Guid.Parse(Required("CLOUDPRINT_CLIENT_ID")),
    Required("CLOUDPRINT_CLIENT_SECRET"),
    [Permission.PrintersRead]);

using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
await foreach (var printer in client.EnumeratePrintersAsync(cancellationToken: timeout.Token))
    Console.WriteLine($"{printer.PrinterId}  {printer.Name}  {printer.Status}");
```

Reuse each client for one account and permission set. The SDK obtains and renews OAuth tokens automatically. For the print methods below, create a client as above with `[Permission.DocumentsWrite, Permission.PrintJobsWrite]` and grant both scopes in the account.

**Calling a print method sends a real job.** Confirm the printer and document first. Save a unique idempotency key before each intended print and store the returned `PrintJobId` for status checks. Each example defines a helper you can put in a separate C# file.

### Print a PDF

Pass the selected printer ID, the path to a small PDF and the saved key. For large files, [upload the document first](https://github.com/cloudprint-me/cloudprint-dotnet/blob/main/docs/printing.md#multipart-documents-raw-labels-and-urls) and print by document ID.

```csharp
using CloudPrint;

static class PdfPrinting
{
    public static Task<PrintJob> PrintAsync(CloudPrintClient client, Guid printerId,
        string pdfPath, string savedKey, CancellationToken ct) =>
        client.PrintJobs.FromFileAsync(printerId, pdfPath, savedKey, cancellationToken: ct);
}
```

### Print a PDF from a URL

CloudPrint fetches the PDF over public HTTPS on port 443. Keep signed URLs out of logs.

```csharp
using CloudPrint;

static class UrlPrinting
{
    public static Task<PrintJob> PrintAsync(CloudPrintClient client, Guid printerId,
        Uri pdfUrl, string savedKey, CancellationToken ct) =>
        client.PrintJobs.FromUrlAsync(printerId, pdfUrl, savedKey, cancellationToken: ct);
}
```

### Print a shipping label

Use a printer that accepts RAW ZPL commands. Check `printer.Capabilities.LanguageProfiles` and `printer.Endpoint.RawPassthroughAvailable` first. The SDK also supports TSPL, CPCL and ESC/POS.

```csharp
using CloudPrint;

static class LabelPrinting
{
    public static Task<PrintJob> PrintAsync(CloudPrintClient client, Guid printerId,
        string zplPath, string savedKey, CancellationToken ct) =>
        client.PrintJobs.FromFileAsync(printerId, zplPath, savedKey,
            new PrintOptions { Intent = PrintIntent.ShippingLabel },
            language: RawLanguage.Zpl, cancellationToken: ct);
}
```

### Check job status

Use a client with `[Permission.PrintJobsRead]` and the saved job ID. If you poll, wait between requests and stop when `job.IsTerminal` is true.

```csharp
using CloudPrint;

static class JobTracking
{
    public static async Task<PrintJob> CheckAsync(CloudPrintClient client, Guid jobId,
        CancellationToken ct)
    {
        try
        {
            return await client.PrintJobs.GetAsync(jobId, ct);
        }
        catch (CloudPrintApiException error)
        {
            Console.Error.WriteLine($"HTTP {(int)error.StatusCode} request={error.RequestId} retry={error.RetryAfter}");
            throw;
        }
    }
}
```

| Status | Meaning |
| --- | --- |
| `Pending` | Waiting for an agent |
| `Reserved` | An agent has claimed the job |
| `Printing` | The agent is processing the job |
| `Printed` | The operating system's print queue accepted the job |
| `Failed` | Printing failed. Check `job.FailureReason` when available |
| `Cancelled` | The job was cancelled |

`Printed` does not confirm physical output.

### Errors and retries

After a timeout or a lost response, the server may already have accepted the job. Retry with the **same key, printer, document and options**. Keep file and URL content unchanged. Use a new key for an intentional reprint. On HTTP 429, respect `RetryAfter` when supplied.

See [transport, credentials and errors](https://github.com/cloudprint-me/cloudprint-dotnet/blob/main/docs/reference.md#transport-credentials-and-errors) for cancellation, token renewal, request replay and `IHttpClientFactory`.

## Developer Platform

Register an application in the [Developer Portal](https://developer.cloudprint.me/). Use a server-side RSA key or [sign with a KMS or HSM](https://github.com/cloudprint-me/cloudprint-dotnet/blob/main/docs/platform.md#sign-with-a-kms-or-hsm).

- [Connect existing accounts](https://github.com/cloudprint-me/cloudprint-dotnet/blob/main/docs/platform.md#connect-an-existing-account) so customers can authorize your application to print through their accounts.
- [Provision Managed Accounts](https://github.com/cloudprint-me/cloudprint-dotnet/blob/main/docs/platform.md#managed-accounts) to create accounts for customers and invite them to connect computers.

## Documentation

- [Printing guide](https://github.com/cloudprint-me/cloudprint-dotnet/blob/main/docs/printing.md) · [Client reference](https://github.com/cloudprint-me/cloudprint-dotnet/blob/main/docs/reference.md) · [Console examples](https://github.com/cloudprint-me/cloudprint-dotnet/blob/main/docs/printing.md#run-the-examples)
- [Developer Platform](https://cloudprint.me/docs/developer-platform/) · [API explorer](https://cloudprint.me/docs/api/v1/explorer/) · [OpenAPI](https://public-api.cloudprint.me/openapi.json)

## Support

[Open an issue](https://github.com/cloudprint-me/cloudprint-dotnet/issues) to report a bug or request a feature. For vulnerabilities, follow the [security policy](https://github.com/cloudprint-me/.github/blob/main/SECURITY.md).

## License

[MIT](https://github.com/cloudprint-me/cloudprint-dotnet/blob/main/LICENSE)
