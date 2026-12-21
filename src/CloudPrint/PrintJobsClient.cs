using System.Buffers.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CloudPrint;

/// <summary>Create jobs with one stable idempotency key per intended print. Reuse it only with the same payload.</summary>
public sealed class PrintJobsClient
{
    private readonly Api _api;
    internal PrintJobsClient(Api api) => _api = api;

    /// <summary>Read the current state of a job.</summary>
    public Task<PrintJob> GetAsync(Guid printJobId, CancellationToken cancellationToken = default) =>
        _api.ReadAsync<PrintJob>(new(HttpMethod.Get, Routes.GetPrintJob(printJobId)), cancellationToken,
            job => IsValid(job) && job.PrintJobId == printJobId);

    /// <summary>Read one page of recent jobs.</summary>
    public Task<Page<PrintJob>> ListAsync(int limit = 20, string? cursor = null, CancellationToken cancellationToken = default) =>
        Jobs(limit).ReadAsync(cursor, cancellationToken);

    private PageQuery<PrintJob> Jobs(int limit) =>
        new(_api, "print_jobs", cursor => Routes.ListPrintJobs + Guard.Page(limit, cursor),
            page => page.Items.All(IsValid));

    /// <summary>Enumerate jobs, fetching one page at a time.</summary>
    public IAsyncEnumerable<PrintJob> EnumerateAsync(int pageSize = 20, CancellationToken cancellationToken = default) =>
        Jobs(pageSize).EnumerateAsync(cancellationToken);

    /// <summary>Print an uploaded document by ID.</summary>
    public Task<PrintJob> CreateAsync(Guid printerId, Guid documentId, string idempotencyKey,
        PrintOptions? options = null, CancellationToken cancellationToken = default)
    {
        var body = Body(printerId, options);
        body["document_id"] = Guard.Id(documentId);
        return SendAsync(Routes.CreatePrintJob, body, idempotencyKey, null, cancellationToken);
    }

    /// <summary>Print a small file in one Base64 request. For large files use Documents.UploadFileAsync and CreateAsync.</summary>
    public async Task<PrintJob> FromFileAsync(Guid printerId, string path, string idempotencyKey, PrintOptions? options = null,
        RawLanguage? language = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
        return await FromBase64Async(printerId, Convert.ToBase64String(bytes), idempotencyKey, options,
            Path.GetFileName(path), language, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Print Base64 data without a data URI prefix. Specify language for RAW or omit it for PDF.</summary>
    public Task<PrintJob> FromBase64Async(Guid printerId, string base64, string idempotencyKey,
        PrintOptions? options = null, string? filename = null, RawLanguage? language = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(base64);
        if (!Base64.IsValid(base64))
            throw new ArgumentException("Expected Base64-encoded document bytes.", nameof(base64));
        var body = InlineBody(printerId, options, filename, language);
        body["document_base64"] = base64;
        return SendAsync(Routes.CreatePrintJobFromBase64, body, idempotencyKey, language, cancellationToken);
    }

    /// <summary>Ask CloudPrint to retrieve a public HTTPS document. Omit language for PDF.</summary>
    public Task<PrintJob> FromUrlAsync(Guid printerId, Uri documentUrl, string idempotencyKey,
        PrintOptions? options = null, string? filename = null, RawLanguage? language = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(documentUrl);
        if (!documentUrl.IsAbsoluteUri || documentUrl.Scheme != "https" || !documentUrl.IsDefaultPort ||
            documentUrl.UserInfo.Length != 0 || documentUrl.Fragment.Length != 0 || !documentUrl.IsWellFormedOriginalString())
            throw new ArgumentException("Supply a public HTTPS URL on port 443 without credentials or a fragment.", nameof(documentUrl));
        var body = InlineBody(printerId, options, filename, language);
        body["document_url"] = documentUrl.OriginalString;
        return SendAsync(Routes.CreatePrintJobFromUrl, body, idempotencyKey, language, cancellationToken);
    }

    private static JsonObject Body(Guid printerId, PrintOptions? options)
    {
        options ??= new();
        options.Validate();
        var body = JsonSerializer.SerializeToNode(options, Api.Json)!.AsObject();
        body["printer_id"] = Guard.Id(printerId);
        return body;
    }

    private static JsonObject InlineBody(Guid printerId, PrintOptions? options, string? filename, RawLanguage? language)
    {
        var body = Body(printerId, options);
        if (filename != null)
            body["document_filename"] = Guard.Filename(filename);
        body["document_format"] = language.HasValue ? "raw" : "pdf";
        if (language.HasValue)
        {
            if (!Enum.IsDefined(language.Value))
                throw new ArgumentOutOfRangeException(nameof(language));
            body["document_raw_language"] = ApiEnum<RawLanguage>.Name(language.Value);
        }
        return body;
    }

    private static bool IsValid(PrintJob job) =>
        job.PrintJobId != Guid.Empty && job.PrinterId != Guid.Empty && job.DocumentId != Guid.Empty &&
        job.DocumentFormat == (job.DocumentRawLanguage.HasValue ? DocumentFormat.Raw : DocumentFormat.Pdf);

    private Task<PrintJob> SendAsync(string path, JsonObject body, string key, RawLanguage? language, CancellationToken ct)
    {
        var printerId = body["printer_id"]!.GetValue<Guid>();
        var documentId = body["document_id"]?.GetValue<Guid>();
        return _api.ReadAsync<PrintJob>(Call.Post(path, body, Guard.Key(key, 128)), ct,
            job => IsValid(job) && job.PrinterId == printerId &&
                (documentId.HasValue ? job.DocumentId == documentId : job.DocumentRawLanguage == language));
    }
}
