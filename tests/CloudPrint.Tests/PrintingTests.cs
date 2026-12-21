using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using static CloudPrint.Tests.TestApi;

namespace CloudPrint.Tests;

public sealed class PrintingTests
{
    [Theory]
    [InlineData("upload", "pdf", null)]
    [InlineData("upload", "raw", "tspl")]
    [InlineData("upload", "pdf", "zpl")]
    [InlineData("base64", "raw", "tspl")]
    [InlineData("url", "raw", "zpl")]
    [InlineData("document", "raw", null)]
    public async Task InconsistentDocumentTypeNeverConfirmsOrRepeatsAWrite(string operation, string format, string? language)
    {
        var result = Object(operation == "upload" ? "UploadedDocument" : "PrintJob");
        result["document_format"] = format;
        result["document_raw_language"] = language;
        var sent = 0;
        using var http = new HttpClient(new TestApi((_, _) =>
        {
            sent++;
            return Task.FromResult(Reply(result.ToJsonString(), 201));
        }));
        var client = CloudPrintClient.FromAccessToken(Token, Options(http));
        using var input = new MemoryStream([1, 2, 3]);
        var error = await Assert.ThrowsAsync<CloudPrintResponseException>(() => operation switch
        {
            "upload" => client.Documents.UploadAsync(input, "label.zpl", RawLanguage.Zpl),
            "base64" => client.PrintJobs.FromBase64Async(PrinterId, "AQID", "key", language: RawLanguage.Zpl),
            "url" => client.PrintJobs.FromUrlAsync(PrinterId, new("https://files.example/a.pdf"), "key"),
            _ => client.PrintJobs.CreateAsync(PrinterId, Id, "key")
        });
        Assert.Equal("test-42", error.RequestId);
        Assert.Equal(1, sent);
    }

    [Fact]
    public async Task UploadedDocumentMustHaveAReusableId()
    {
        var document = Object("UploadedDocument");
        document["document_id"] = Guid.Empty;
        using var http = new HttpClient(new TestApi((_, _) => Task.FromResult(Reply(document.ToJsonString(), 201))));
        var client = CloudPrintClient.FromAccessToken(Token, Options(http));
        using var input = new MemoryStream([1, 2, 3]);
        await Assert.ThrowsAsync<CloudPrintResponseException>(() => client.Documents.UploadAsync(input, "a.pdf"));
    }

    [Fact]
    public async Task InconsistentDocumentIsRejectedOnJobLookupAndEnumeration()
    {
        var page = Object("PrintJobList");
        var job = page["print_jobs"]![0]!;
        job["document_raw_language"] = "zpl";
        using var http = new HttpClient(new TestApi((request, _) => Task.FromResult(Reply(
            (request.RequestUri!.Query.Length == 0 ? job : page).ToJsonString()))));
        var jobs = CloudPrintClient.FromAccessToken(Token, Options(http)).PrintJobs;
        await Assert.ThrowsAsync<CloudPrintResponseException>(() => jobs.GetAsync(Id));
        await Assert.ThrowsAsync<CloudPrintResponseException>(() => jobs.EnumerateAsync().ToListAsync().AsTask());
    }

    [Theory]
    [InlineData("document_id")]
    [InlineData("printer_id")]
    [InlineData("print_job_id")]
    public async Task InconsistentConfirmationNeverConfirmsOrRepeatsAWrite(string field)
    {
        var sent = 0;
        using var http = new HttpClient(new TestApi((_, _) =>
        {
            sent++;
            var job = Object("PrintJob");
            job[field] = field == "print_job_id" ? Guid.Empty : AccountId;
            return Task.FromResult(Reply(job.ToJsonString(), 201));
        }));
        var client = CloudPrintClient.FromAccessToken(Token, Options(http));
        var error = await Assert.ThrowsAsync<CloudPrintResponseException>(() =>
            client.PrintJobs.CreateAsync(PrinterId, Id, "saved-key"));
        Assert.Equal("test-42", error.RequestId);
        Assert.Equal(1, sent);
    }

    [Fact]
    public async Task MultipartPreservesUtf8FilenameInTheFieldReadByPhp()
    {
        const string filename = "Накладная № 42.pdf";
        using var http = new HttpClient(new TestApi(async (request, ct) =>
        {
            if (request.Headers.Authorization == null) return OAuth();
            var declaredLength = request.Content!.Headers.ContentLength;
            var bytes = await request.Content.ReadAsByteArrayAsync(ct);
            Assert.Contains($"filename=\"{filename}\"", Encoding.UTF8.GetString(bytes));
            Assert.Equal(bytes.Length, declaredLength);
            return Reply(Object("UploadedDocument").ToJsonString(), 201);
        }));
        var client = new CloudPrintClient(ClientId, Secret, options: Options(http));
        using var source = new MemoryStream("document"u8.ToArray());
        await client.Documents.UploadAsync(source, filename);
    }

    [Fact]
    public async Task DocumentFilenamesHaveAByteLimit()
    {
        using var http = new HttpClient(new TestApi((_, _) => throw new InvalidOperationException("Unexpected HTTP")));
        var client = new CloudPrintClient(ClientId, Secret, options: Options(http));
        var tooLong = new string('я', 126) + ".pdf";
        await Assert.ThrowsAnyAsync<ArgumentException>(() => client.Documents.UploadAsync(Stream.Null, tooLong));
        await Assert.ThrowsAnyAsync<ArgumentException>(() =>
            client.PrintJobs.FromBase64Async(PrinterId, "AQID", "k", filename: tooLong));
    }

    [Fact]
    public async Task DocumentUrlsRequireTheStandardHttpsPort()
    {
        using var http = new HttpClient(new TestApi((_, _) => throw new InvalidOperationException("Unexpected HTTP")));
        var client = new CloudPrintClient(ClientId, Secret, options: Options(http));
        await Assert.ThrowsAnyAsync<ArgumentException>(() =>
            client.PrintJobs.FromUrlAsync(PrinterId, new("https://files.example:8443/doc.pdf"), "k"));
    }

    [Theory]
    [InlineData("document")]
    [InlineData("base64")]
    [InlineData("url")]
    [InlineData("file")]
    public async Task RejectedPrintReusesExactBytesAndKey(string input)
    {
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllBytesAsync(path, [1, 2, 3]);
            var sent = new List<byte[]>();
            var issued = 0;
            using var http = new HttpClient(new TestApi(async (request, ct) =>
            {
                if (request.Headers.Authorization == null) return OAuth($"token-{++issued}");
                sent.Add(await request.Content!.ReadAsByteArrayAsync(ct));
                Assert.Equal("stable-order-key", request.Headers.GetValues("Idempotency-Key").Single());
                Assert.Equal("token-" + sent.Count, request.Headers.Authorization.Parameter);
                if (sent.Count == 1)
                {
                    if (input == "file") File.Delete(path);
                    return Reply("", 401);
                }
                return Reply(Object("PrintJob").ToJsonString(), 201);
            }));
            var jobs = new CloudPrintClient(ClientId, Secret, options: Options(http)).PrintJobs;
            const string key = "stable-order-key";
            _ = await (input switch
            {
                "file" => jobs.FromFileAsync(PrinterId, path, key),
                "base64" => jobs.FromBase64Async(PrinterId, "AQID", key),
                "url" => jobs.FromUrlAsync(PrinterId, new("https://files.example/doc.pdf"), key),
                _ => jobs.CreateAsync(PrinterId, Id, key)
            });
            Assert.Equal(2, sent.Count);
            Assert.Equal(sent[0], sent[1]);
            if (input == "file")
                Assert.Equal("AQID", JsonNode.Parse(sent[0])!["document_base64"]!.ToString());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData(RawLanguage.Zpl, "zpl")]
    [InlineData(RawLanguage.Escpos, "escpos")]
    [InlineData(RawLanguage.Cpcl, "cpcl")]
    [InlineData(RawLanguage.Tspl, "tspl")]
    [InlineData(null, null)]
    public async Task MultipartReplaysWholeStreamAndLeavesItOpen(RawLanguage? language, string? expected)
    {
        var bodies = new List<byte[]>();
        using var http = new HttpClient(new TestApi(async (request, ct) =>
        {
            if (request.Headers.Authorization == null) return OAuth();
            bodies.Add(await request.Content!.ReadAsByteArrayAsync(ct));
            if (bodies.Count == 1) return Reply("", 401);
            var result = Object("UploadedDocument");
            result["document_format"] = expected == null ? "pdf" : "raw";
            result["document_raw_language"] = expected;
            return Reply(result.ToJsonString(), 201);
        }));
        var client = new CloudPrintClient(ClientId, Secret, options: Options(http));
        using var input = new MemoryStream("from-the-start"u8.ToArray()) { Position = 5 };
        var upload = await client.Documents.UploadAsync(input, "data.bin", language);
        Assert.True(input.CanRead);
        Assert.Equal(2, bodies.Count);
        Assert.Equal(bodies[0], bodies[1]);
        var text = Encoding.UTF8.GetString(bodies[0]);
        Assert.Contains("from-the-start", text);
        if (expected == null)
        {
            Assert.Contains("application/pdf", text);
            Assert.DoesNotContain("document_raw_language", text);
        }
        else
        {
            Assert.Contains("application/octet-stream", text);
            Assert.Contains("\r\n" + expected + "\r\n", text);
        }
        Assert.Equal(language, upload.DocumentRawLanguage);
    }

    [Fact]
    public async Task NonSeekableSourceIsSentOnlyOnceAndRejectedTokenIsForgotten()
    {
        var issued = 0;
        var uploads = 0;
        using var http = new HttpClient(new TestApi(async (request, ct) =>
        {
            if (request.Headers.Authorization == null) return OAuth($"token-{++issued}");
            Assert.Contains("one-shot", await request.Content!.ReadAsStringAsync(ct));
            uploads++;
            return Reply("", 401);
        }));
        var client = new CloudPrintClient(ClientId, Secret, options: Options(http));
        using var source = new OneShot();
        await Assert.ThrowsAsync<CloudPrintApiException>(() => client.Documents.UploadAsync(source, "a.pdf"));
        Assert.True(source.CanRead);
        Assert.Equal(1, uploads);
        Assert.Equal("token-2", (await client.GetAccessTokenAsync()).GetValue());
    }

    [Fact]
    public async Task LocalUploadAndPreCancelledFileReads()
    {
        using var http = new HttpClient(new TestApi(async (request, ct) =>
        {
            if (request.Headers.Authorization == null) return OAuth();
            Assert.Contains("pdf-data", await request.Content!.ReadAsStringAsync(ct));
            return Reply(Object("UploadedDocument").ToJsonString(), 201);
        }));
        var client = new CloudPrintClient(ClientId, Secret, options: Options(http));
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, "pdf-data");
            await client.Documents.UploadFileAsync(path);
            using var exclusive = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var cancelled = new CancellationToken(true);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                client.Documents.UploadFileAsync(path, cancellationToken: cancelled));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                client.PrintJobs.FromFileAsync(PrinterId, path, "k", cancellationToken: cancelled));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("pending", false)]
    [InlineData("reserved", false)]
    [InlineData("printing", false)]
    [InlineData("printed", true)]
    [InlineData("cancelled", true)]
    [InlineData("failed", true)]
    public async Task TerminalStatesMatchExecutionLifecycle(string status, bool final)
    {
        var result = Object("PrintJob");
        result["status"] = status;
        using var http = new HttpClient(new TestApi((request, _) =>
            Task.FromResult(request.Headers.Authorization == null ? OAuth() : Reply(result.ToJsonString()))));
        var client = new CloudPrintClient(ClientId, Secret, options: Options(http));
        var job = await client.PrintJobs.GetAsync(Id);
        Assert.Equal(final, job.IsTerminal);
        Assert.Equal(status, job.Status.ToString().ToLowerInvariant());
    }

    [Fact]
    public async Task InvalidInputFailsBeforeAnyHttpCall()
    {
        using var http = new HttpClient(new TestApi((_, _) => throw new InvalidOperationException("Unexpected HTTP")));
        var options = Options(http);
        var client = new CloudPrintClient(ClientId, Secret, options: options);
        var jobs = client.PrintJobs;
        using var key = RSA.Create(2048);
        var app = new DeveloperClient("cp_app_test", ClientId, key, options);
        var onboarding = new Onboarding(new("https://app.example/callback"), "valid");
        foreach (var invalid in new PrintOptions[]
        {
            new() { Copies = 0 }, new() { Copies = 100 }, new() { Dpi = 71 }, new() { Dpi = 2401 },
            new() { MediaWidthMm = 40 }, new() { MediaHeightMm = 0, MediaWidthMm = 20 },
            new() { OffsetXMm = -2001 }, new() { MarginBottomMm = -1 }, new() { Intent = (PrintIntent)999 }
        })
            await Assert.ThrowsAnyAsync<ArgumentException>(() => jobs.CreateAsync(PrinterId, Id, "k", invalid));

        foreach (var invalid in new[] { "", "a b", "a\nb", "кириллица", new string('a', 129) })
            await Assert.ThrowsAnyAsync<ArgumentException>(() => jobs.CreateAsync(PrinterId, Id, invalid));
        await Assert.ThrowsAsync<ArgumentException>(() => jobs.FromBase64Async(PrinterId, "%", "k"));
        await Assert.ThrowsAsync<ArgumentException>(() => jobs.FromUrlAsync(PrinterId, new("http://x.example"), "k"));
        await Assert.ThrowsAsync<ArgumentException>(() => client.Documents.UploadAsync(Stream.Null, "../name"));
        using var readOnly = new MemoryStream([1], writable: false);
        await Assert.ThrowsAsync<ArgumentException>(() => new DownloadsClient(options).DownloadAsync("setup.pkg", readOnly));
        using var closed = new MemoryStream();
        closed.Dispose();
        await Assert.ThrowsAsync<ArgumentException>(() => client.Documents.UploadAsync(closed, "invoice.pdf"));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            client.Documents.UploadAsync(Stream.Null, "data.bin", (RawLanguage)999));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            jobs.FromBase64Async(PrinterId, "AQID", "k", language: (RawLanguage)999));
        await Assert.ThrowsAsync<ArgumentException>(() => new DownloadsClient(options).DownloadAsync("..", Stream.Null));
        await Assert.ThrowsAsync<ArgumentException>(() => app.ManagedAccounts.CreateInvitationAsync(Id, onboarding, "bad key"));
        await Assert.ThrowsAsync<ArgumentException>(() => app.ManagedAccounts.CreateAsync("c", "n", onboarding, new string('k', 201)));
        await Assert.ThrowsAsync<ArgumentException>(() => app.ManagedAccounts.CreateAsync("c\n", "n", onboarding, "key"));
        await Assert.ThrowsAsync<ArgumentException>(() => app.ManagedAccounts.ListAsync(cursor: Id.ToString(), externalCustomerId: "x"));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => jobs.ListAsync(101));
        Assert.Throws<ArgumentException>(() => new Onboarding(new("https://example.test"), new string('я', 257)));
        Assert.Throws<ArgumentException>(() => app.ForInstallation(Id, []));
        Assert.Throws<ArgumentException>(() => new CloudPrintClient(ClientId, Secret, []));
        Assert.Throws<ArgumentException>(() => new DownloadsClient(new() { ApiOrigin = new("http://api.example") }));
        Assert.Throws<ArgumentException>(() => new DownloadsClient(new() { RequestId = "bad header" }));
    }

    private sealed class OneShot() : MemoryStream("one-shot"u8.ToArray())
    {
        public override bool CanSeek => false;
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }
    }
}
