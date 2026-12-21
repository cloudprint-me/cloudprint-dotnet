using System.Net;
using System.Net.Http.Headers;
using System.Text;
using static CloudPrint.Tests.TestApi;

namespace CloudPrint.Tests;

public sealed class TransportTests
{
    [Fact]
    public async Task BrokenPrintErrorBodyPreservesRateLimitWithoutRepeatingWrite()
    {
        var sends = 0;
        using var http = new HttpClient(new TestApi((_, _) =>
        {
            sends++;
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests) { Content = new BrokenContent() };
            response.Headers.RetryAfter = new(TimeSpan.FromSeconds(30));
            response.Headers.Add("X-Request-Id", "print-limit");
            return Task.FromResult(response);
        }));
        var client = CloudPrintClient.FromAccessToken(Token, Options(http));
        var error = await Assert.ThrowsAsync<CloudPrintApiException>(() =>
            client.PrintJobs.CreateAsync(PrinterId, Id, "saved-key"));
        Assert.Equal(HttpStatusCode.TooManyRequests, error.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(30), error.RetryAfter);
        Assert.Equal("print-limit", error.RequestId);
        Assert.DoesNotContain(Secret, error.ToString());
        Assert.Equal(1, sends);
    }

    [Fact]
    public async Task RejectedTokenRefreshDoesNotDependOnReadingAnErrorBody()
    {
        var issued = 0;
        var rejected = new BrokenContent();
        using var http = new HttpClient(new TestApi((request, _) =>
        {
            if (request.Headers.Authorization == null) return Task.FromResult(OAuth($"token-{++issued}"));
            if (request.Headers.Authorization.Parameter == "token-1")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized) { Content = rejected });
            Assert.True(rejected.Disposed);
            Assert.Equal("token-2", request.Headers.Authorization.Parameter);
            return Task.FromResult(Printers());
        }));
        var client = new CloudPrintClient(ClientId, Secret, options: Options(http));
        Assert.Empty((await client.ListPrintersAsync()).Items);
        Assert.Equal(2, issued);
    }

    [Fact]
    public async Task TransportCancellationDoesNotExposeHandlerDiagnostics()
    {
        using var stop = new CancellationTokenSource();
        using var http = new HttpClient(new TestApi((_, ct) =>
        {
            stop.Cancel();
            throw new OperationCanceledException(Secret, ct);
        }));
        var client = CloudPrintClient.FromAccessToken(Token, Options(http));
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.ListPrintersAsync(cancellationToken: stop.Token));
        Assert.Equal(stop.Token, error.CancellationToken);
        Assert.DoesNotContain(Secret, error.ToString());
    }

    [Fact]
    public async Task BodyTimeoutDisposesResponseAndKeepsHttpClientUsable()
    {
        var content = new StreamingContent();
        var requests = 0;
        using var http = new HttpClient(new TestApi((_, _) => Task.FromResult(++requests == 1
            ? new HttpResponseMessage { Content = content } : Printers())))
        {
            Timeout = TimeSpan.FromMilliseconds(250)
        };
        var client = CloudPrintClient.FromAccessToken(Token, Options(http));
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var error = await Assert.ThrowsAsync<CloudPrintTransportException>(() =>
            client.ListPrintersAsync(cancellationToken: guard.Token));
        Assert.True(error.IsTimeout);
        Assert.True(content.Disposed);
        Assert.Empty((await client.ListPrintersAsync()).Items);
    }

    [Fact]
    public async Task InterruptedDownloadRetainsRequestIdAndLeavesDestinationOpen()
    {
        var requests = 0;
        using var http = new HttpClient(new TestApi((_, _) =>
        {
            requests++;
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new BrokenContent() };
            response.Headers.Add("X-Request-Id", "interrupted-download");
            return Task.FromResult(response);
        }));
        using var destination = new MemoryStream();
        var error = await Assert.ThrowsAsync<CloudPrintTransportException>(() =>
            new DownloadsClient(Options(http)).DownloadAsync("setup.pkg", destination));
        Assert.Equal("interrupted-download", error.RequestId);
        Assert.DoesNotContain(Secret, error.ToString());
        Assert.True(destination.CanWrite);
        Assert.Equal(1, requests);
    }

    [Fact]
    public async Task BrokenInstallerErrorBodyPreservesStatusAndRetryHeaders()
    {
        using var http = new HttpClient(new TestApi((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new BrokenContent() };
            response.Headers.RetryAfter = new(TimeSpan.FromSeconds(45));
            response.Headers.Add("X-Request-Id", "download-42");
            return Task.FromResult(response);
        }));
        var error = await Assert.ThrowsAsync<CloudPrintApiException>(() =>
            new DownloadsClient(Options(http)).DownloadAsync("setup.pkg", Stream.Null));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, error.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(45), error.RetryAfter);
        Assert.Equal("download-42", error.RequestId);
        Assert.DoesNotContain(Secret, error.ToString());
    }

    private sealed class BrokenContent : HttpContent
    {
        internal bool Disposed { get; private set; }

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            throw new IOException(Secret);

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    [Theory]
    [InlineData(302)]
    [InlineData(403)]
    [InlineData(409)]
    [InlineData(422)]
    [InlineData(429)]
    [InlineData(500)]
    [InlineData(503)]
    public async Task HttpFailuresRetainDiagnosticsAndNeverRepeatPrints(int status)
    {
        var prints = 0;
        using var http = new HttpClient(new TestApi((request, _) =>
        {
            if (request.RequestUri!.AbsolutePath == "/oauth/token") return Task.FromResult(OAuth());
            prints++;
            var response = Reply("""
                {"error":"invalid_request","error_code":"invalid_printer","message":"diagnostic text",
                 "details":{"reason":"offline"}}
                """, status);
            response.Headers.RetryAfter = new(TimeSpan.Zero);
            response.Headers.Add("X-Request-Id", "server-id");
            return Task.FromResult(response);
        }));
        var client = new CloudPrintClient(ClientId, Secret, options: Options(http));
        var error = await Assert.ThrowsAsync<CloudPrintApiException>(() => client.PrintJobs.CreateAsync(PrinterId, Id, "job"));
        Assert.Equal(status, (int)error.StatusCode);
        Assert.Equal("invalid_request", error.Error);
        Assert.Equal("invalid_printer", error.ErrorCode);
        Assert.Equal("server-id", error.RequestId);
        Assert.Equal(TimeSpan.Zero, error.RetryAfter);
        Assert.Equal("offline", error.Details!.Value.GetProperty("reason").GetString());
        Assert.DoesNotContain("diagnostic text", error.ToString());
        Assert.Equal(1, prints);
    }

    [Fact]
    public async Task EmptyErrorPreservesDateBasedRetryAndClientRequestId()
    {
        using var http = new HttpClient(new TestApi((_, _) =>
        {
            var response = Reply("", 429);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(DateTimeOffset.UtcNow.AddMinutes(2));
            return Task.FromResult(response);
        }));
        var error = await Assert.ThrowsAsync<CloudPrintApiException>(() => new DownloadsClient(Options(http)).GetReleasesAsync());
        Assert.InRange(error.RetryAfter!.Value.TotalSeconds, 100, 120);
        Assert.Null(error.ErrorCode);
        Assert.Equal("test-42", error.RequestId);
    }

    [Fact]
    public async Task InvalidCredentialsDoNotTriggerRefresh()
    {
        var count = 0;
        using var http = new HttpClient(new TestApi((_, _) =>
        {
            count++;
            return Task.FromResult(Reply("""{"error":"invalid_client","error_description":"bad credential"}""", 401));
        }));
        var client = new CloudPrintClient(ClientId, Secret, options: Options(http));
        var error = await Assert.ThrowsAsync<CloudPrintApiException>(() => client.ListAgentsAsync());
        Assert.Equal("invalid_client", error.Error);
        Assert.Equal("bad credential", error.Description);
        Assert.Equal(1, count);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AmbiguousWriteFailureDoesNotLeakOrRetry(bool timeout)
    {
        var requests = 0;
        using var http = new HttpClient(new TestApi((request, _) =>
        {
            if (request.RequestUri!.AbsolutePath == "/oauth/token") return Task.FromResult(OAuth());
            requests++;
            if (timeout) throw new TaskCanceledException(Token);
            throw new HttpRequestException(Secret);
        }));
        var client = new CloudPrintClient(ClientId, Secret, options: Options(http));
        var error = await Assert.ThrowsAsync<CloudPrintTransportException>(() =>
            client.PrintJobs.FromBase64Async(PrinterId, "AQID", "k"));
        Assert.Equal(timeout, error.IsTimeout);
        Assert.Equal(1, requests);
        Assert.DoesNotContain(Secret, error.ToString());
        Assert.DoesNotContain(Token, error.ToString());
        Assert.Null(error.InnerException);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("""{"printers":[]}""")]
    [InlineData("""{"printers":null,"next_cursor":null}""")]
    [InlineData("""{"printers":[null],"next_cursor":null}""")]
    [InlineData("""{"printers":[{}],"next_cursor":null}""")]
    [InlineData("""{"printers":[],"next_cursor":false}""")]
    [InlineData("""{"printers":[],"next_cursor":" "}""")]
    [InlineData("""{"printers":[],"next_cursor":"abc","next_cursor":null}""")]
    public async Task InvalidPagesCannotSilentlyTruncateResults(string json)
    {
        using var http = new HttpClient(new TestApi((request, _) =>
            Task.FromResult(request.Headers.Authorization == null ? OAuth() : Reply(json))));
        var client = new CloudPrintClient(ClientId, Secret, options: Options(http));
        var error = await Assert.ThrowsAsync<CloudPrintResponseException>(() => client.ListPrintersAsync());
        Assert.Equal("test-42", error.RequestId);
    }

    [Fact]
    public async Task DownloadStreamsBeforeCompletionAndPropagatesCancellation()
    {
        using var destination = new MemoryStream();
        using var ct = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var content = new StreamingContent();
        using var http = new HttpClient(new TestApi((request, _) =>
        {
            Assert.Null(request.Headers.Authorization);
            return Task.FromResult(new HttpResponseMessage { Content = content });
        }));
        var transfer = new DownloadsClient(Options(http)).DownloadAsync("setup.pkg", destination, ct.Token);
        await content.Started.Task.WaitAsync(ct.Token);
        Assert.Equal("part", Encoding.UTF8.GetString(destination.ToArray()));
        await ct.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => transfer);
        Assert.True(content.Disposed);
        Assert.True(destination.CanWrite);
    }

    private sealed class StreamingContent : HttpContent
    {
        internal readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal bool Disposed { get; private set; }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            throw new InvalidOperationException("Cancellation token was not forwarded.");

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken ct)
        {
            await stream.WriteAsync("part"u8.ToArray(), ct);
            Started.SetResult();
            await Task.Delay(Timeout.Infinite, ct);
        }

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}
