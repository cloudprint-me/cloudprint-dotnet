using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using static CloudPrint.Tests.TestApi;

namespace CloudPrint.Tests;

public sealed class OpenApiTests
{
    private const string CanonicalOrigin = "https://public-api.cloudprint.me";
    private const string Gateway = "https://gateway.example.test:8443";
    private const string Recipient = "https://recipient.example.test:9443";

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, null)]
    [InlineData(true, Gateway)]
    [InlineData(false, Gateway)]
    public async Task AssertionAudienceStaysCanonicalRegardlessOfHttpOrigin(bool partner, string? origin)
    {
        using var key = RSA.Create(2048);
        var audiencePath = partner ? "/partner-api/v1" : $"/developer-api/v1/app-installations/{Id:D}/access-tokens";
        var requestPath = partner ? $"/partner-api/v1/accounts/{Id:D}" : audiencePath;
        using var http = new HttpClient(new TestApi((request, _) =>
        {
            Assert.Equal((origin ?? CanonicalOrigin) + requestPath, request.RequestUri!.AbsoluteUri);
            AssertAssertion(request.Headers.Authorization!.Parameter!, key, [], audiencePath);
            var result = Object(partner ? "PartnerManagedAccountView" : "IssuedInstallationAccessToken");
            return Task.FromResult(Reply(result.ToJsonString()));
        }));
        var options = origin == null ? new CloudPrintOptions { HttpClient = http }
            : new CloudPrintOptions { HttpClient = http, ApiOrigin = new(origin) };
        var app = new DeveloperClient("cp_app_test", ClientId, key, options);
        if (partner) await app.ManagedAccounts.GetAsync(Id);
        else await app.ForInstallation(Id).GetAccessTokenAsync();
    }

    [Fact]
    public async Task ExplicitAudienceLeavesGatewayAndConsentAddressesUnchanged()
    {
        using var key = RSA.Create(2048);
        var jtis = new HashSet<Guid>();
        var installationPath = $"/developer-api/v1/app-installations/{Id:D}/access-tokens";
        using var http = new HttpClient(new TestApi((request, _) =>
        {
            var partner = request.Method == HttpMethod.Get;
            var path = partner ? $"/partner-api/v1/accounts/{Id:D}" : installationPath;
            Assert.Equal(Gateway + path, request.RequestUri!.AbsoluteUri);
            AssertAssertion(request.Headers.Authorization!.Parameter!, key, jtis,
                partner ? "/partner-api/v1" : installationPath, Recipient);
            var result = Object(partner ? "PartnerManagedAccountView" : "IssuedInstallationAccessToken");
            return Task.FromResult(Reply(result.ToJsonString()));
        }));
        var options = new CloudPrintOptions
        {
            HttpClient = http,
            ApiOrigin = new(Gateway),
            AudienceOrigin = new(Recipient + "/"),
            AccountOrigin = new("https://accounts.example.test:8444")
        };
        var app = DeveloperClient.FromSigner("cp_app_test", ClientId, (input, _) =>
            Task.FromResult(key.SignData(input.Span, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)), options);
        var consent = app.GetAuthorizationUrl(new("https://shop.example/return"), "state", [Permission.PrintersRead]);
        Assert.Equal("https://accounts.example.test:8444/app/installations/new", consent.GetLeftPart(UriPartial.Path));
        await app.ManagedAccounts.GetAsync(Id);
        await app.ForInstallation(Id).GetAccessTokenAsync();
        Assert.Equal(2, jtis.Count);
    }

    [Fact]
    public async Task InstallationTokensStayIsolatedAcrossAudiencesOnTheSameGateway()
    {
        using var key = RSA.Create(2048);
        var jtis = new HashSet<Guid>();
        var path = $"/developer-api/v1/app-installations/{Id:D}/access-tokens";
        using var http = new HttpClient(new TestApi((request, _) =>
        {
            Assert.Equal(Gateway + path, request.RequestUri!.AbsoluteUri);
            var recipient = jtis.Count == 0 ? CanonicalOrigin : Recipient;
            AssertAssertion(request.Headers.Authorization!.Parameter!, key, jtis, path, recipient);
            var result = Object("IssuedInstallationAccessToken");
            result["access_token"] = $"token-{jtis.Count}";
            return Task.FromResult(Reply(result.ToJsonString()));
        }));
        var first = new DeveloperClient("cp_app_test", ClientId, key,
            new() { HttpClient = http, ApiOrigin = new(Gateway) }).ForInstallation(Id);
        var second = new DeveloperClient("cp_app_test", ClientId, key,
            new() { HttpClient = http, ApiOrigin = new(Gateway), AudienceOrigin = new(Recipient) }).ForInstallation(Id);
        var firstToken = await first.GetAccessTokenAsync();
        var secondToken = await second.GetAccessTokenAsync();
        Assert.Equal("token-1", firstToken.GetValue());
        Assert.Equal("token-2", secondToken.GetValue());
        Assert.Same(firstToken, await first.GetAccessTokenAsync());
        Assert.Same(secondToken, await second.GetAccessTokenAsync());
    }

    [Fact]
    public async Task ExercisesEveryOperationAndEveryAccountActionOverHttp()
    {
        using var key = RSA.Create(2048);
        var seen = new HashSet<string>();
        var jtis = new HashSet<Guid>();
        var actions = new HashSet<string>();
        var operations = Contract.Paths.SelectMany(path => path.Value!.AsObject()
            .Select(method => (Path: path.Key, Verb: method.Key, Spec: method.Value!))).ToArray();
        var actionParameter = Contract.Paths["/partner-api/v1/accounts/{relationshipId}/{action}"]!["post"]!["parameters"]!
            .AsArray().Single(p => p!["name"]?.ToString() == "action")!;
        var actionNames = actionParameter["schema"]!["enum"]!.AsArray().Select(n => n!.ToString()).ToArray();

        async Task<HttpResponseMessage> Respond(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!;
            Assert.Equal(Base, uri.GetLeftPart(UriPartial.Authority));
            Assert.Equal("test-42", request.Headers.GetValues("X-Request-Id").Single());
            var path = uri.AbsolutePath.Replace(Id.ToString(), "{relationshipId}")
                .Replace("installations/{relationshipId}", "installations/{installationId}")
                .Replace("agent-enrollments/{relationshipId}", "agent-enrollments/{enrollmentId}")
                .Replace("agents/{relationshipId}", "agents/{agentId}")
                .Replace("print-jobs/{relationshipId}", "print-jobs/{printJobId}")
                .Replace("installers/setup%20x64.exe", "installers/{filename}");
            var segment = uri.Segments[^1];
            if (actionNames.Contains(segment))
            {
                actions.Add(segment);
                path = path[..^segment.Length] + "{action}";
            }
            var (_, _, operation) = Assert.Single(operations, op =>
                op.Path == path && op.Verb == request.Method.Method.ToLowerInvariant());
            var id = operation["operationId"]!.ToString();
            seen.Add(id);
            var auth = operation["security"]?[0]?.AsObject().Single().Key;
            switch (auth)
            {
                case "developerApplicationAssertion":
                    Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
                    AssertAssertion(request.Headers.Authorization!.Parameter!, key, jtis,
                        path.StartsWith("/partner-api/", StringComparison.Ordinal) ? "/partner-api/v1" : uri.AbsolutePath);
                    break;
                case "BearerAuth": Assert.Equal("Bearer " + Token, request.Headers.Authorization?.ToString()); break;
                case null: Assert.Null(request.Headers.Authorization); break;
                default: Assert.Fail(auth); break;
            }

            var parameters = operation["parameters"]!.AsArray();
            if (parameters.Any(p => p!["name"]?.ToString() == "Idempotency-Key"))
                Assert.Equal($"{id}-42", request.Headers.GetValues("Idempotency-Key").Single());
            else
                Assert.False(request.Headers.Contains("Idempotency-Key"));
            var query = Parse(uri.Query.TrimStart('?'));
            foreach (var (name, value) in query)
            {
                var parameter = Assert.Single(parameters, p => p!["name"]?.ToString() == name && p["in"]?.ToString() == "query");
                Assert.NotNull(parameter);
                if (name == "limit") Assert.InRange(int.Parse(value!.ToString()), 1, 100);
            }
            if (id == "listPrintJobs") Assert.Equal("?limit=7&cursor=a%2Bb%2F%3D", uri.Query);
            if (id == "listPartnerManagedAccounts") Assert.Equal("custom +&", query["external_customer_id"]!.ToString());
            if (id == "getPartnerUsage") Assert.Equal("?period=2026-03", uri.Query);
            if (operation["requestBody"] != null)
                await AssertBody(request, operation, ct);
            else
                Assert.Null(request.Content);

            var success = operation["responses"]!.AsObject().First(k => k.Key.StartsWith('2'));
            var status = int.Parse(success.Key);
            if (status == 204) return new(HttpStatusCode.NoContent);
            var content = success.Value!["content"]!.AsObject().Single();
            if (content.Key == "application/octet-stream") return new(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) };
            var result = Contract.Sample(content.Value!["schema"]!)!.AsObject();
            if (id == "getApiClientContext")
            {
                result["installation_id"] = null;
                result.Remove("permissions");
                result.Remove("application_id");
                result.Remove("application_name");
            }
            if (id is "uploadDocument" or "createPrintJob" or "createPrintJobFromBase64" or "getPrintJob")
            {
                result["document_format"] = "raw";
                result["document_raw_language"] = "zpl";
                result[id == "uploadDocument" ? "mime_type" : "document_mime_type"] = "application/octet-stream";
            }
            if (id == "listPrintJobs") result["next_cursor"] = "page-two";
            if (id == "createPartnerManagedAccount") result["external_customer_id"] = "remote-42";
            if (id == "listPartnerManagedAccounts") result["data"]![0]!["external_customer_id"] = "custom +&";
            if (id == "getPartnerManagedAccount") result["status"] = "active";
            return Reply(result.ToJsonString(), status);
        }

        using var http = new HttpClient(new TestApi(Respond));
        var options = Options(http);
        Permission[] permissions = [Permission.PrintersRead];
        var account = new CloudPrintClient(ClientId, Secret, permissions, options);
        var token = await account.GetAccessTokenAsync();
        Assert.Equal(Token, token.GetValue());
        Assert.DoesNotContain(Token, JsonSerializer.Serialize(token));
        Assert.DoesNotContain(Token, token.ToString()!);
        Assert.Equal(AccountId, (await account.GetMeAsync()).AccountId);
        Assert.Equal(AgentStatus.Online, Assert.Single((await account.ListAgentsAsync()).Items).Status);
        var printer = Assert.Single((await account.ListPrintersAsync()).Items);
        Assert.True(printer.Endpoint.SystemPrintAvailable);
        Assert.Equal(RawLanguage.Tspl, Assert.Single(printer.Capabilities.LanguageProfiles).Language);
        Assert.Equal(StatusReason.ConfiguredOffline, Assert.Single(printer.StatusEvidence.Reasons));
        using var source = new MemoryStream([0, 1, 2]);
        var document = await account.Documents.UploadAsync(source, "label.zpl", RawLanguage.Zpl);
        Assert.True(source.CanRead);
        var jobs = account.PrintJobs;
        var settings = new PrintOptions
        {
            Copies = 2,
            Intent = PrintIntent.A4Document,
            ColorMode = ColorMode.Color,
            DuplexMode = DuplexMode.DuplexLongEdge,
            MediaWidthMm = 210,
            MediaHeightMm = 297,
            Dpi = 300,
            Orientation = Orientation.Landscape,
            ScaleMode = ScaleMode.Fit,
            OffsetXMm = -1.5m,
            OffsetYMm = 2,
            MarginTopMm = 3,
            MarginRightMm = 4,
            MarginBottomMm = 5,
            MarginLeftMm = 6
        };
        var job = await jobs.CreateAsync(PrinterId, document.DocumentId, "createPrintJob-42", settings);
        Assert.Equal(RawLanguage.Zpl, job.DocumentRawLanguage);
        Assert.False((await jobs.GetAsync(job.PrintJobId)).IsTerminal);
        await jobs.FromBase64Async(PrinterId, "AQID", "createPrintJobFromBase64-42", settings, "label.zpl", RawLanguage.Zpl);
        await jobs.FromUrlAsync(PrinterId, new("https://files.example/a%2Fb.pdf"), "createPrintJobFromUrl-42", settings);
        Assert.Equal("page-two", (await jobs.ListAsync(7, "a+b/=")).NextCursor);

        var app = new DeveloperClient("cp_app_test", ClientId, key, options);
        var installation = app.ForInstallation(Id, permissions, AccountId);
        Assert.Equal(Id, (await installation.GetAccessTokenAsync()).InstallationId);
        var accounts = app.ManagedAccounts;
        var onboarding = new Onboarding(new("https://app.example/callback?shop=42"), "test-state");
        var managed = await accounts.CreateAsync("remote-42", "Shop", onboarding, "createPartnerManagedAccount-42", permissions);
        Assert.Equal(Link, managed.GetOnboardingUrl());
        Assert.DoesNotContain(Link, JsonSerializer.Serialize(managed));
        Assert.True((await accounts.GetAsync(Id)).IsReadyToPrint);
        Assert.Single((await accounts.ListAsync(externalCustomerId: "custom +&")).Items);
        var invite = await accounts.CreateInvitationAsync(Id, onboarding, "createPartnerAgentEnrollment-42", "Desk", Id);
        Assert.Equal(Link, invite.GetOnboardingUrl());
        Assert.DoesNotContain("one-time", JsonSerializer.Serialize(invite));
        Assert.DoesNotContain("one-time", invite.ToString()!);
        Assert.Single((await accounts.ListInvitationsAsync(Id)).Items);
        await accounts.GetInvitationAsync(Id, Id);
        await accounts.RevokeInvitationAsync(Id, Id);
        Assert.Single((await accounts.ListAgentsAsync(Id)).Items);
        await accounts.RevokeAgentAsync(Id, Id);
        await accounts.SuspendAsync(Id);
        await accounts.ResumeAsync(Id);
        await accounts.CloseAsync(Id);
        Assert.Equal(1, (await app.GetUsageAsync(new(2026, 3, 10))).PrintJobs);

        var downloads = new DownloadsClient(options);
        Assert.Single((await downloads.GetReleasesAsync()).Releases);
        using var destination = new MemoryStream();
        await downloads.DownloadAsync("setup x64.exe", destination);
        Assert.True(destination.CanWrite);
        Assert.Equal(new byte[] { 1, 2, 3 }, destination.ToArray());
        Assert.Equal(24, seen.Count);
        Assert.Equal(operations.Select(op => op.Spec["operationId"]!.ToString()).Order(), seen.Order());
        Assert.Equal(actionNames.Order(), actions.Order());
    }

    internal static void AssertAssertion(string jwt, RSA key, HashSet<Guid> jtis, string audiencePath,
        string audienceOrigin = CanonicalOrigin)
    {
        var parts = jwt.Split('.');
        Assert.Equal(3, parts.Length);
        Assert.True(key.VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]),
            Base64Url.DecodeFromChars(parts[2]), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
        var header = JsonNode.Parse(Base64Url.DecodeFromChars(parts[0]))!;
        var claims = JsonNode.Parse(Base64Url.DecodeFromChars(parts[1]))!;
        Assert.Equal("RS256", header["alg"]!.ToString());
        Assert.Equal(ClientId.ToString(), header["kid"]!.ToString());
        Assert.Equal("cp_app_test", claims["iss"]!.ToString());
        Assert.Equal("cp_app_test", claims["sub"]!.ToString());
        Assert.Equal(audienceOrigin + audiencePath, claims["aud"]!.ToString());
        var issued = claims["iat"]!.GetValue<long>();
        Assert.InRange(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - issued, 0, 60);
        Assert.InRange(claims["exp"]!.GetValue<long>() - issued, 1, 300);
        Assert.True(jtis.Add(Guid.ParseExact(claims["jti"]!.ToString(), "D")));
    }

    private static JsonObject Parse(string query)
    {
        var result = new JsonObject();
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = pair.Split('=', 2);
            result.Add(WebUtility.UrlDecode(parts[0]), WebUtility.UrlDecode(parts[1]));
        }
        return result;
    }

    private static async Task AssertBody(HttpRequestMessage request, JsonNode operation, CancellationToken ct)
    {
        var content = Assert.Single(operation["requestBody"]!["content"]!.AsObject());
        Assert.Equal(content.Key, request.Content?.Headers.ContentType?.MediaType);
        var schema = Contract.Resolve(content.Value!["schema"]!);
        JsonObject body;
        if (content.Key == "multipart/form-data")
        {
            body = new();
            foreach (var part in Assert.IsType<MultipartFormDataContent>(request.Content))
            {
                var field = part.Headers.ContentDisposition!.Name!.Trim('"');
                if (field == "file")
                {
                    Assert.Equal("label.zpl", part.Headers.ContentDisposition.FileName!.Trim('"'));
                    Assert.Equal(new byte[] { 0, 1, 2 }, await part.ReadAsByteArrayAsync(ct));
                    body[field] = "binary";
                }
                else body[field] = await part.ReadAsStringAsync(ct);
            }
            Assert.Equal("raw", body["document_format"]!.ToString());
            Assert.Equal("zpl", body["document_raw_language"]!.ToString());
        }
        else
        {
            var text = await request.Content!.ReadAsStringAsync(ct);
            body = content.Key == "application/json" ? JsonNode.Parse(text)!.AsObject() : Parse(text);
        }
        Contract.Check(schema, body);
        switch (operation["operationId"]!.ToString())
        {
            case "issueOAuthToken":
                Assert.Equal(Secret, body["client_secret"]!.ToString());
                Assert.Equal(ClientId.ToString(), body["client_id"]!.ToString());
                Assert.Equal("printers:read", body["scope"]!.ToString());
                break;
            case "issueInstallationAccessToken":
                Assert.Equal("printers:read", body["permissions"]![0]!.ToString());
                break;
            case "createPartnerManagedAccount":
            case "createPartnerAgentEnrollment":
                Assert.Equal("test-state", body["agent_onboarding"]!["state"]!.ToString());
                Assert.Equal("https://app.example/callback?shop=42", body["agent_onboarding"]!["return_uri"]!.ToString());
                Assert.Equal(schema["properties"]!.AsObject().Count, body.Count);
                break;
            case "createPrintJobFromBase64":
                Assert.Equal("AQID", body["document_base64"]!.ToString());
                Assert.Equal("zpl", body["document_raw_language"]!.ToString());
                break;
            case "createPrintJobFromUrl":
                Assert.Equal("https://files.example/a%2Fb.pdf", body["document_url"]!.ToString());
                Assert.Equal("pdf", body["document_format"]!.ToString());
                break;
        }
        if (body.ContainsKey("printer_id"))
        {
            Assert.Equal(PrinterId.ToString(), body["printer_id"]!.ToString());
            Assert.Equal("a4_document", body["intent"]!.ToString());
            Assert.Equal(-1.5m, body["offset_x_mm"]!.GetValue<decimal>());
            Assert.Equal(6, body["margin_left_mm"]!.GetValue<int>());
            foreach (var field in Contract.Schemas["CreatePrintJobRequest"]!["properties"]!.AsObject())
                if (field.Key != "document_id") Assert.NotNull(body[field.Key]);
        }
    }
}
