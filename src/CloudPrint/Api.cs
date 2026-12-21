using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CloudPrint;

internal sealed record Call(HttpMethod Method, string Path, Func<HttpContent>? Body = null,
    string? Key = null, bool Replayable = true)
{
    internal static Call Post(string path, object payload, string? key = null)
    {
        // Materialize once. The bytes and key must remain identical across a token refresh.
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, Api.Json);
        return new(HttpMethod.Post, path, () => new ByteArrayContent(bytes)
        {
            Headers = { ContentType = new MediaTypeHeaderValue("application/json") }
        }, key);
    }
}

internal sealed class Api
{
    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        AllowDuplicateProperties = false,
        Converters = { new ApiEnumConverter() }
    };

    private static readonly HttpClient Shared = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        ConnectTimeout = TimeSpan.FromSeconds(10)
    });

    private readonly HttpClient _http;
    private readonly string? _requestId;
    private readonly Func<CancellationToken, Task<string>>? _bearer;
    private readonly TokenSource? _tokens;
    private readonly string _origin;

    internal Api(CloudPrintOptions options, Func<CancellationToken, Task<string>>? bearer = null, TokenSource? tokens = null)
    {
        _origin = Guard.Origin(options.ApiOrigin);
        _http = options.HttpClient ?? Shared;
        _requestId = options.RequestId;
        if (_requestId != null && (_requestId.Length is 0 or > 128 ||
            _requestId.Any(c => !char.IsAsciiLetterOrDigit(c) && !"._:-".Contains(c))))
            throw new ArgumentException("Invalid request ID.", nameof(options));
        _bearer = bearer;
        _tokens = tokens;
    }

    internal Task<T> ReadAsync<T>(Call call, CancellationToken ct, Func<T, bool>? valid = null) =>
        ReadAsync(call, root =>
        {
            var value = root.Deserialize<T>(Json);
            return value != null && (valid == null || valid(value)) ? value : throw new JsonException();
        }, ct);

    internal async Task<T> ReadAsync<T>(Call call, Func<JsonElement, T> parse, CancellationToken ct)
    {
        using var response = await SendAsync(call, ct).ConfigureAwait(false);
        var bytes = await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        try
        {
            return parse(JsonSerializer.Deserialize<JsonElement>(bytes, Json));
        }
        catch (JsonException)
        {
            throw new CloudPrintResponseException(RequestId(response));
        }
    }

    internal async Task DeleteAsync(string path, CancellationToken ct)
    {
        using var response = await SendAsync(new(HttpMethod.Delete, path), ct).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.NoContent)
            throw new CloudPrintResponseException(RequestId(response));
    }

    internal async Task DownloadAsync(string path, Stream destination, CancellationToken ct)
    {
        using var response = await SendAsync(new(HttpMethod.Get, path), ct, stream: true).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.OK)
            throw new CloudPrintResponseException(RequestId(response));
        try
        {
            await response.Content.CopyToAsync(destination, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            ct.ThrowIfCancellationRequested();
            throw new CloudPrintTransportException(RequestId(response), timeout: true);
        }
        catch (HttpRequestException)
        {
            ct.ThrowIfCancellationRequested();
            throw new CloudPrintTransportException(RequestId(response));
        }
    }

    private async Task<HttpResponseMessage> SendAsync(Call call, CancellationToken ct, bool stream = false)
    {
        ct.ThrowIfCancellationRequested();
        for (var attempt = 0; ; attempt++)
        {
            var token = _tokens == null ? null : await _tokens.GetAsync(ct).ConfigureAwait(false);
            if (_http.DefaultRequestHeaders.Contains("Authorization"))
                throw new ArgumentException("Supply an HttpClient without default authorization headers.");
            using var request = new HttpRequestMessage(call.Method, _origin + call.Path);
            var bearer = token?.GetValue();
            if (_bearer != null)
                bearer = await _bearer(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (bearer != null)
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            if (_requestId != null)
                request.Headers.Add("X-Request-Id", _requestId);
            if (call.Key != null)
                request.Headers.Add("Idempotency-Key", call.Key);
            request.Content = call.Body?.Invoke();

            // Read status first. Buffering in HttpClient would hide 401 and Retry-After on a broken body.
            // Keep the configured timeout and buffer limit for non-streaming responses.
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(_http.Timeout);
            HttpResponseMessage? response = null;
            try
            {
                response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                    deadline.Token).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                {
                    if (!stream)
                        await response.Content.LoadIntoBufferAsync(_http.MaxResponseContentBufferSize,
                            deadline.Token).ConfigureAwait(false);
                    ct.ThrowIfCancellationRequested();
                    var success = response;
                    response = null; // Ownership passes to the reader.
                    return success;
                }

                if (response.StatusCode == HttpStatusCode.Unauthorized && token != null)
                {
                    _tokens!.Reject(token);
                    if (attempt == 0 && call.Replayable)
                        continue;
                }

                var error = await ReadErrorAsync(response.Content, deadline.Token).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                throw new CloudPrintApiException(response, RequestId(response), error);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
            {
                ct.ThrowIfCancellationRequested();
                throw new CloudPrintTransportException(response == null ? _requestId : RequestId(response),
                    timeout: ex is OperationCanceledException);
            }
            finally
            {
                response?.Dispose();
            }
        }
    }

    private async Task<JsonElement> ReadErrorAsync(HttpContent content, CancellationToken ct)
    {
        try
        {
            await content.LoadIntoBufferAsync(_http.MaxResponseContentBufferSize, ct).ConfigureAwait(false);
            var bytes = await content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
            return JsonSerializer.Deserialize<JsonElement>(bytes, Json);
        }
        catch (Exception ex) when (ex is JsonException or HttpRequestException or IOException or OperationCanceledException)
        {
            return default; // The status and headers are still valid. The caller checks cancellation.
        }
    }

    private string? RequestId(HttpResponseMessage response) =>
        response.Headers.TryGetValues("X-Request-Id", out var values) ? values.FirstOrDefault() : _requestId;
}

internal sealed class PageQuery<T>(Api api, string field, Func<string?, string> path, Func<Page<T>, bool>? valid = null)
{
    internal Task<Page<T>> ReadAsync(string? cursor, CancellationToken ct) => ReadAsync(cursor, null, ct);

    private Task<Page<T>> ReadAsync(string? cursor, HashSet<string>? seen, CancellationToken ct) =>
        api.ReadAsync(new(HttpMethod.Get, path(cursor)), root =>
        {
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(field, out var data) ||
                !root.TryGetProperty("next_cursor", out var next))
                throw new JsonException();
            var items = data.Deserialize<T[]>(Api.Json);
            var nextCursor = next.Deserialize<string?>(Api.Json);
            if (items == null || items.Any(item => item == null))
                throw new JsonException();
            if (nextCursor != null && (string.IsNullOrWhiteSpace(nextCursor) ||
                (seen == null ? nextCursor == cursor : !seen.Add(nextCursor))))
                throw new JsonException();
            var page = new Page<T>(Array.AsReadOnly(items), nextCursor);
            return valid?.Invoke(page) == false ? throw new JsonException() : page;
        }, ct);

    internal async IAsyncEnumerable<T> EnumerateAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string? cursor = null;
        do
        {
            ct.ThrowIfCancellationRequested();
            var page = await ReadAsync(cursor, seen, ct).ConfigureAwait(false);
            cursor = page.NextCursor;
            foreach (var item in page.Items)
            {
                ct.ThrowIfCancellationRequested();
                yield return item;
            }
        } while (cursor != null);
    }
}
