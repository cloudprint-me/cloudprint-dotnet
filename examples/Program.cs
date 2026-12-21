using System.Net;
using System.Security.Cryptography;
using CloudPrint;

using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
var ct = timeout.Token;
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    timeout.Cancel();
};

try
{
    switch (args)
    {
        case [] or ["--help"]:
            Console.WriteLine("""
                Run with dotnet run --project examples -- <command>
                Offline:  errors
                Account:  printers | status <job-id>
                  Set CLOUDPRINT_CLIENT_ID and CLOUDPRINT_CLIENT_SECRET.
                Developer Application:  usage | accounts | installation <installation-id> <account-id>
                  Set CLOUDPRINT_APP_CLIENT_ID, CLOUDPRINT_KEY_ID and CLOUDPRINT_KEY_PATH.
                Real printing requires an explicit --submit and a persisted idempotency key:
                  pdf <printer-id> <path> <key> --submit
                  zpl <printer-id> <path> <key> --submit
                  url <printer-id> <key> --submit   (set CLOUDPRINT_DOCUMENT_URL)
                """);
            return 0;
        case ["errors"]:
            using (var http = new HttpClient(new RateLimitedApi()))
            {
                var demo = CloudPrintClient.FromAccessToken("demo", new() { HttpClient = http });
                await demo.ListPrintersAsync(cancellationToken: ct);
                return 1;
            }
        case ["printers"]:
            await ListPrintersAsync(Account(Permission.PrintersRead), ct);
            break;
        case ["status", var jobId]:
            Show(await Account(Permission.PrintJobsRead).PrintJobs.GetAsync(Guid.Parse(jobId), ct));
            break;
        case ["pdf" or "zpl", _, _, "--submit", ..] or ["url", _, "--submit", ..]:
            Console.Error.WriteLine("No request was sent. Provide an idempotency key before --submit.");
            return 2;
        case ["pdf" or "zpl", _, _, _] or ["url", _, _]:
            Console.Error.WriteLine("No request was sent. Check the printer and document, then add --submit to print.");
            return 2;
        case ["pdf" or "zpl", var printerId, var path, var key, "--submit"]:
            var language = args[0] == "zpl" ? RawLanguage.Zpl : (RawLanguage?)null;
            Show(await Account(Permission.DocumentsWrite, Permission.PrintJobsWrite).PrintJobs.FromFileAsync(
                Guid.Parse(printerId), path, key, language: language, cancellationToken: ct));
            break;
        case ["url", var target, var urlKey, "--submit"]:
            Show(await Account(Permission.DocumentsWrite, Permission.PrintJobsWrite).PrintJobs.FromUrlAsync(
                Guid.Parse(target), new Uri(Required("CLOUDPRINT_DOCUMENT_URL")), urlKey, cancellationToken: ct));
            break;
        case ["usage"] or ["accounts"] or ["installation", _, _]:
            using (var rsa = RSA.Create())
            {
                rsa.ImportFromPem(await File.ReadAllTextAsync(Required("CLOUDPRINT_KEY_PATH"), ct));
                var app = new DeveloperClient(Required("CLOUDPRINT_APP_CLIENT_ID"), Guid.Parse(Required("CLOUDPRINT_KEY_ID")), rsa);
                if (args[0] == "usage")
                {
                    var usage = await app.GetUsageAsync(cancellationToken: ct);
                    Console.WriteLine($"{usage.Period}  jobs={usage.PrintJobs}");
                }
                else if (args[0] == "accounts")
                {
                    await foreach (var account in app.ManagedAccounts.EnumerateAsync(cancellationToken: ct))
                        Console.WriteLine($"{account.RelationshipId}  {account.Status}  ready={account.IsReadyToPrint}");
                }
                else
                {
                    var installation = app.ForInstallation(Guid.Parse(args[1]), [Permission.PrintersRead], Guid.Parse(args[2]));
                    await ListPrintersAsync(installation, ct);
                }
            }
            break;
        default:
            Console.Error.WriteLine("Invalid arguments. Run with --help. No request was sent.");
            return 2;
    }
    return 0;
}
catch (CloudPrintApiException error)
{
    Console.Error.WriteLine($"HTTP {(int)error.StatusCode} request={error.RequestId} retry={error.RetryAfter}");
    return args is ["errors"] && error.StatusCode == HttpStatusCode.TooManyRequests ? 0 : 1;
}
catch (CloudPrintException error)
{
    Console.Error.WriteLine($"{error.GetType().Name} request={error.RequestId}");
    return 1;
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("Cancelled. Check the original operation before retrying.");
    return 1;
}
catch (Exception error) when (error is IOException or ArgumentException or FormatException or
    InvalidOperationException or CryptographicException or UnauthorizedAccessException)
{
    Console.Error.WriteLine("Check the arguments, permissions, input files and required environment variables.");
    return 2;
}

static string Required(string name) =>
    Environment.GetEnvironmentVariable(name) ?? throw new InvalidOperationException($"Set {name}.");

static CloudPrintClient Account(params Permission[] scopes) =>
    new(Guid.Parse(Required("CLOUDPRINT_CLIENT_ID")), Required("CLOUDPRINT_CLIENT_SECRET"), scopes);

static async Task ListPrintersAsync(CloudPrintClient client, CancellationToken ct)
{
    await foreach (var printer in client.EnumeratePrintersAsync(cancellationToken: ct))
        Console.WriteLine($"{printer.PrinterId}  {printer.Status}  {printer.Name}");
}

static void Show(PrintJob job) => Console.WriteLine($"{job.PrintJobId}  {job.Status}");

sealed class RateLimitedApi : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
        response.Headers.RetryAfter = new(TimeSpan.FromSeconds(30));
        response.Headers.Add("X-Request-Id", "example");
        return Task.FromResult(response);
    }
}
