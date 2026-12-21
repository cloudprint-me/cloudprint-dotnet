# Print from .NET

[Install the SDK and list your printers](https://github.com/cloudprint-me/cloudprint-dotnet/blob/main/README.md#install) before sending a job. Each example below defines helper methods for your application. Call a print method only after the user or your workflow has confirmed the printer and document.

## Print a PDF

For inline PDF, RAW and URL submissions, grant and request `documents:write` and `print_jobs:write`. Add `print_jobs:read` for status checks.

```csharp
using CloudPrint;

static class Invoices
{
    public static Task<PrintJob> PrintAsync(CloudPrintClient client, Guid printerId, string pdfPath,
        string savedKey, CancellationToken ct) =>
        client.PrintJobs.FromFileAsync(printerId, pdfPath, savedKey,
            new PrintOptions { Copies = 1 }, cancellationToken: ct);
}
```

**Persist a unique key before each intended print.** Use 1–128 visible ASCII characters without spaces. After a timeout, retry only with the same key and identical input. Use a new key for an intentional reprint. The SDK requires a key even though the HTTP API makes it optional.

Save `job.PrintJobId`. Later, call `await client.PrintJobs.GetAsync(id, ct)`. A job progresses through `Pending`, `Reserved` and `Printing`. `IsTerminal` covers `Printed`, `Failed` and `Cancelled`. Check `FailureReason` when available. `Printed` confirms handoff to the operating system's print queue. Physical output can still fail.

## Multipart documents, RAW labels and URLs

`FromFileAsync` reads a small file into memory and sends one Base64 request. For large documents, use a multipart upload and persist the returned document ID before requesting a print. This lets you retry the print without uploading again.

```csharp
using CloudPrint;

static class Printing
{
    public static async Task<Guid> UploadAsync(CloudPrintClient client, Stream pdf, CancellationToken ct)
    {
        var document = await client.Documents.UploadAsync(pdf, "batch.pdf", cancellationToken: ct);
        return document.DocumentId;
    }

    public static Task<PrintJob> PrintBatchAsync(CloudPrintClient client, Guid printerId,
        Guid documentId, string key, CancellationToken ct) =>
        client.PrintJobs.CreateAsync(printerId, documentId, key, cancellationToken: ct);

    public static Task<PrintJob> LabelAsync(CloudPrintClient client, Guid printerId,
        byte[] zpl, string key, CancellationToken ct) =>
        client.PrintJobs.FromBase64Async(printerId, Convert.ToBase64String(zpl), key,
            new PrintOptions
            {
                Intent = PrintIntent.ShippingLabel,
                MediaWidthMm = 58, MediaHeightMm = 40, Dpi = 203
            }, "label.zpl", RawLanguage.Zpl, ct);

    public static Task<PrintJob> ReceiptAsync(CloudPrintClient client, Guid printerId,
        Uri publicHttpsUrl, string key, CancellationToken ct) =>
        client.PrintJobs.FromUrlAsync(printerId, publicHttpsUrl, key, cancellationToken: ct);
}
```

Omit `language` for PDF. RAW supports `Zpl`, `Tspl`, `Cpcl` and `Escpos`. Document filenames can contain up to 255 UTF-8 bytes. For URL printing, CloudPrint must be able to fetch the document over public HTTPS on port 443. The SDK sends the URL to CloudPrint and never downloads the source document itself.

The SDK checks the document format and RAW language in upload and inline print confirmations. A mismatch raises `CloudPrintResponseException`. The job may already exist. Keep its original key and input when investigating the result.

Check `Printer.Capabilities`, `Endpoint` and `StatusEvidence` before selecting settings. `PrintOptions` covers copies, intent, color, duplex, paired media dimensions, DPI, scaling, orientation, X/Y offsets and all four margins. Measurements use millimetres.

`Documents.UploadFileAsync` opens and closes its file. `UploadAsync` leaves your stream open and reads seekable inputs from position zero. Supply a non-seekable input at its start. Keep the stream unchanged and exclusively available until the task finishes.

## Run the examples

From the repository root, try the offline commands first. They need no credentials and never contact CloudPrint.

```sh
dotnet run --project examples -- --help
dotnet run --project examples -- errors
```

The other commands contact CloudPrint. Use the Account API Client variables from the [quick start](https://github.com/cloudprint-me/cloudprint-dotnet/blob/main/README.md#list-your-printers) for `printers` and `status <job-id>`. For Developer Application commands, set `CLOUDPRINT_APP_CLIENT_ID`, `CLOUDPRINT_KEY_ID` and `CLOUDPRINT_KEY_PATH` (a protected PEM file). Run `usage`, `accounts` or `installation <installation-id> <account-id>` with trusted IDs.

```sh
dotnet run --project examples -- printers
dotnet run --project examples -- status "$JOB_ID"
dotnet run --project examples -- usage
dotnet run --project examples -- accounts
dotnet run --project examples -- installation "$INSTALLATION_ID" "$ACCOUNT_ID"
```

**These commands submit real print jobs.** Set the target printer ID and a distinct, persisted idempotency key for each operation. Set `CLOUDPRINT_DOCUMENT_URL` in the environment for the URL example. Only use ZPL on a compatible printer. Omitting `--submit` prevents submission.

```sh
dotnet run --project examples -- pdf "$PRINTER_ID" invoice.pdf "$PDF_KEY" --submit
dotnet run --project examples -- zpl "$PRINTER_ID" label.zpl "$LABEL_KEY" --submit
dotnet run --project examples -- url "$PRINTER_ID" "$URL_KEY" --submit
```

See [errors and retries](https://github.com/cloudprint-me/cloudprint-dotnet/blob/main/docs/reference.md#transport-credentials-and-errors) for HTTP errors and timeouts.
