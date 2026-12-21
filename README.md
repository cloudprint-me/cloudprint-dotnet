<a href="https://cloudprint.me/"><img src="https://raw.githubusercontent.com/cloudprint-me/.github/main/assets/logo.svg" alt="CloudPrint" width="56" height="56"></a>

# CloudPrint SDK for .NET

[![CI](https://github.com/cloudprint-me/cloudprint-dotnet/actions/workflows/ci.yml/badge.svg?branch=main&event=push)](https://github.com/cloudprint-me/cloudprint-dotnet/actions/workflows/ci.yml?query=branch%3Amain)
[![Coverage 99.5%](https://img.shields.io/badge/coverage-99.5%25-blue)](https://github.com/cloudprint-me/cloudprint-dotnet/actions/workflows/ci.yml?query=branch%3Amain)
[![.NET 10+](https://img.shields.io/badge/.NET-10%2B-512BD4)](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](https://github.com/cloudprint-me/cloudprint-dotnet/blob/main/LICENSE)

Print PDFs, labels and receipts on a local printer from a .NET server. CloudPrint Agent runs on the computer connected to the printer.

[Documentation](https://cloudprint.me/docs/) · [API reference](https://cloudprint.me/docs/api/v1/) · [Account](https://my.cloudprint.me/) · [Examples](https://github.com/cloudprint-me/cloudprint-dotnet/blob/main/examples/Program.cs)

![Your .NET application sends a job through CloudPrint to the printer.](https://raw.githubusercontent.com/cloudprint-me/.github/main/assets/print-flow.jpg)

## Install

Use the [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0). The library targets `net10.0` and has no runtime NuGet dependencies. Run these commands from an empty directory to create a console app with the local package.

```sh
git clone --depth 1 https://github.com/cloudprint-me/cloudprint-dotnet.git
dotnet pack cloudprint-dotnet/src/CloudPrint -c Release -o packages
dotnet new console -f net10.0 -o PrintDemo
dotnet package add CloudPrint --project PrintDemo --source "$PWD/packages"
```

If you clear the NuGet cache, restore the package from the same directory with `dotnet restore PrintDemo --source "$PWD/packages"`.

## List your printers

1. [Connect CloudPrint Agent](https://cloudprint.me/docs/getting-started/) on a computer that can already print to your printer.
2. [Create an Account API Client](https://cloudprint.me/docs/api/authentication/) with `printers:read`. Set `CLOUDPRINT_CLIENT_ID` and `CLOUDPRINT_CLIENT_SECRET` on your server. Keep credentials out of source control and logs.
3. Replace `PrintDemo/Program.cs` with the code below. Run `dotnet run --project PrintDemo` from the directory you started in. This only lists printers.

![Install CloudPrint Agent, link the computer to your account and select a printer.](https://raw.githubusercontent.com/cloudprint-me/.github/main/assets/agent-setup.jpg)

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

## Print a PDF

Grant `documents:write` and `print_jobs:write`. Set `PRINTER_ID` to an ID from the list. Save a unique `PDF_KEY` for this print request. Put a small PDF named `invoice.pdf` in your current directory.

**Check the printer and file before running this command.** The [console example](https://github.com/cloudprint-me/cloudprint-dotnet/blob/main/examples/Program.cs) submits a real job only with `--submit`.

```sh
dotnet run --project cloudprint-dotnet/examples -- pdf "$PRINTER_ID" invoice.pdf "$PDF_KEY" --submit
```

Save the job ID as `JOB_ID`. With `print_jobs:read`, run `dotnet run --project cloudprint-dotnet/examples -- status "$JOB_ID"`. A `Printed` status means the operating system accepted the job. Check physical output at the printer.

After a timeout, retry with the **same key, printer, file and options**. Use a new key for an intentional reprint. On HTTP 429, respect `RetryAfter`. See [errors and retries](https://github.com/cloudprint-me/cloudprint-dotnet/blob/main/docs/reference.md#transport-credentials-and-errors).

## More examples

- [Print a PDF in C#, upload large documents or send ZPL and URLs](https://github.com/cloudprint-me/cloudprint-dotnet/blob/main/docs/printing.md).
- [Connect existing customer accounts](https://github.com/cloudprint-me/cloudprint-dotnet/blob/main/docs/platform.md#connect-an-existing-account) through the [Developer Platform](https://cloudprint.me/docs/developer-platform/).
- [Create Managed Accounts and invite computers](https://github.com/cloudprint-me/cloudprint-dotnet/blob/main/docs/platform.md#managed-accounts).
- [Browse client methods, authentication options and pagination](https://github.com/cloudprint-me/cloudprint-dotnet/blob/main/docs/reference.md).

[Issues](https://github.com/cloudprint-me/cloudprint-dotnet/issues) · [Security](https://github.com/cloudprint-me/.github/blob/main/SECURITY.md) · [MIT license](https://github.com/cloudprint-me/cloudprint-dotnet/blob/main/LICENSE)
