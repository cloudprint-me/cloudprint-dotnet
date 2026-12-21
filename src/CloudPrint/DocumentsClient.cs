using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace CloudPrint;

/// <summary>Stream reusable PDFs or RAW documents via multipart form data.</summary>
public sealed class DocumentsClient
{
    private readonly Api _api;
    internal DocumentsClient(Api api) => _api = api;

    /// <summary>Upload a local file, closing it on completion, failure or cancellation. Omit language for PDF.</summary>
    public async Task<UploadedDocument> UploadFileAsync(string path, RawLanguage? language = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return await UploadAsync(file, Path.GetFileName(path), language, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Upload a caller-owned stream. Seekable inputs start at zero on every attempt. Other inputs are sent once.</summary>
    public Task<UploadedDocument> UploadAsync(Stream source, string filename, RawLanguage? language = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!source.CanRead)
            throw new ArgumentException("The source must be readable.", nameof(source));
        Guard.Filename(filename);
        if (language.HasValue && !Enum.IsDefined(language.Value))
            throw new ArgumentOutOfRangeException(nameof(language));

        var boundary = Guid.NewGuid().ToString("N");
        HttpContent Body()
        {
            if (source.CanSeek)
                source.Position = 0;
            var content = new MultipartFormDataContent(boundary)
            {
                HeaderEncodingSelector = static (_, _) => Encoding.UTF8
            };
            var file = new BorrowedStreamContent(source);
            file.Headers.ContentType = new MediaTypeHeaderValue(language.HasValue ? "application/octet-stream" : "application/pdf");
            // PHP reads filename verbatim. The filename overload emits encoded words and filename*.
            file.Headers.ContentDisposition = ContentDispositionHeaderValue.Parse(
                $"form-data; name=\"file\"; filename=\"{filename}\"");
            content.Add(file);
            content.Add(new StringContent(language.HasValue ? "raw" : "pdf"), "document_format");
            if (language.HasValue)
                content.Add(new StringContent(ApiEnum<RawLanguage>.Name(language.Value)), "document_raw_language");
            return content;
        }

        return _api.ReadAsync<UploadedDocument>(new(HttpMethod.Post, Routes.UploadDocument, Body,
            Replayable: source.CanSeek), cancellationToken,
            document => document.DocumentId != Guid.Empty && document.DocumentRawLanguage == language &&
                document.DocumentFormat == (language.HasValue ? DocumentFormat.Raw : DocumentFormat.Pdf));
    }

    // StreamContent takes ownership of its input, including a non-seekable stream at EOF.
    private sealed class BorrowedStreamContent(Stream source) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            source.CopyToAsync(stream);

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken ct) =>
            source.CopyToAsync(stream, ct);

        protected override bool TryComputeLength(out long length)
        {
            length = source.CanSeek ? source.Length : 0;
            return source.CanSeek;
        }
    }
}
