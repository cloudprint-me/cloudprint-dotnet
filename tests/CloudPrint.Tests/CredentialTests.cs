using System.Net;
using System.Security.Cryptography;
using static CloudPrint.Tests.TestApi;

namespace CloudPrint.Tests;

public sealed class CredentialTests
{
    [Theory]
    [InlineData("http://recipient.example.test")]
    [InlineData("https://user@recipient.example.test")]
    [InlineData("https://recipient.example.test/partner-api/v1")]
    [InlineData("https://recipient.example.test/path/..")]
    [InlineData("https://recipient.example.test?tenant=example")]
    [InlineData("https://recipient.example.test/#fragment")]
    [InlineData("/relative")]
    public void InvalidAudienceOriginFailsBeforeSigningOrSending(string origin)
    {
        using var http = new HttpClient(new TestApi((_, _) => throw new InvalidOperationException("Unexpected HTTP")));
        var options = new CloudPrintOptions { HttpClient = http, AudienceOrigin = new(origin, UriKind.RelativeOrAbsolute) };
        Assert.Throws<ArgumentException>(() => DeveloperClient.FromSigner("cp_app_test", ClientId,
            (_, _) => throw new InvalidOperationException("Unexpected signing"), options));
    }

    [Theory]
    [InlineData("https://api.example/base/..")]
    [InlineData("https://api.example/%2e/")]
    [InlineData("https://@api.example")]
    [InlineData("https://api.example?redirect=example")]
    public void AmbiguousOriginsAreNotUsedForSigningOrTransport(string origin)
    {
        var options = new CloudPrintOptions { ApiOrigin = new Uri(origin) };
        Assert.Throws<ArgumentException>(() => CloudPrintClient.FromAccessToken(Token, options));
        Assert.Throws<ArgumentException>(() => DeveloperClient.FromSigner("cp_app_test", ClientId,
            (_, _) => throw new InvalidOperationException("Unexpected signing"), options));
    }

    [Fact]
    public async Task SuppliedTokensStayIsolatedOnSharedTransportWithoutIssuanceMetadata()
    {
        var received = new List<string>();
        using var http = new HttpClient(new TestApi((request, _) =>
        {
            Assert.Equal("/api/v1/printers", request.RequestUri!.AbsolutePath);
            received.Add(request.Headers.Authorization!.ToString());
            return Task.FromResult(Printers());
        }));
        var first = CloudPrintClient.FromAccessToken("token-1+/==", Options(http));
        var second = CloudPrintClient.FromAccessToken("token.2~", Options(http));
        await first.ListPrintersAsync();
        await second.ListPrintersAsync();
        await first.ListPrintersAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(() => first.GetAccessTokenAsync());
        Assert.Equal(["Bearer token-1+/==", "Bearer token.2~", "Bearer token-1+/=="], received);
        Assert.Null(http.DefaultRequestHeaders.Authorization);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Bearer token")]
    [InlineData("a=b")]
    [InlineData("==")]
    [InlineData("secret\r\nX-Header: injected")]
    [InlineData("abc,secret")]
    public void InvalidBearerIsRejectedBeforeTransport(string value)
    {
        var error = Assert.Throws<ArgumentException>(() => CloudPrintClient.FromAccessToken(value));
        Assert.DoesNotContain("secret", error.ToString());
    }

    [Fact]
    public async Task SuppliedTokenCannotCauseAutomaticReplayOfUnauthorizedPrint()
    {
        var sends = 0;
        using var http = new HttpClient(new TestApi((request, _) =>
        {
            Assert.Equal("/api/v1/print-jobs", request.RequestUri!.AbsolutePath);
            Assert.Equal("single-print", Assert.Single(request.Headers.GetValues("Idempotency-Key")));
            Assert.Equal("Bearer " + Token, request.Headers.Authorization!.ToString());
            sends++;
            return Task.FromResult(Reply("""{"error":"invalid_token"}""", 401));
        }));
        var client = CloudPrintClient.FromAccessToken(Token, Options(http));
        var failure = await Assert.ThrowsAsync<CloudPrintApiException>(() =>
            client.PrintJobs.CreateAsync(PrinterId, Id, "single-print"));
        Assert.Equal(HttpStatusCode.Unauthorized, failure.StatusCode);
        Assert.Equal("invalid_token", failure.Error);
        Assert.DoesNotContain(Token, failure.ToString());
        Assert.Equal(1, sends);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SuppliedTokenUsesServerIdentityAndRejectsInconsistentContext(bool installation)
    {
        var context = Object("ApiClientContext");
        if (installation)
        {
            context["authorization_mode"] = "app_installation";
            context.Remove("client_app_id");
            context.Remove("client_app_name");
            context.Remove("scopes");
        }
        else
        {
            context["installation_id"] = null;
            context.Remove("application_id");
            context.Remove("application_name");
            context.Remove("permissions");
        }
        using var http = new HttpClient(new TestApi((request, _) =>
        {
            Assert.Equal("/api/v1/me", request.RequestUri!.AbsolutePath);
            return Task.FromResult(Reply(context.ToJsonString()));
        }));
        var client = CloudPrintClient.FromAccessToken(Token, Options(http));
        Assert.Equal(AccountId, (await client.GetMeAsync()).AccountId);
        context["account_id"] = Guid.Empty;
        await Assert.ThrowsAsync<CloudPrintResponseException>(() => client.GetMeAsync());
        context["account_id"] = AccountId;
        context["installation_id"] = installation ? null : Id.ToString();
        await Assert.ThrowsAsync<CloudPrintResponseException>(() => client.GetMeAsync());
    }

    [Fact]
    public async Task ExternalSignerGetsOnlySigningInputAndCancellationForBothAudiences()
    {
        using var key = RSA.Create(2048);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var jtis = new HashSet<Guid>();
        var tokens = new List<CancellationToken>();
        async Task<byte[]> SignAsync(ReadOnlyMemory<byte> input, CancellationToken ct)
        {
            await Task.Yield();
            tokens.Add(ct);
            return key.SignData(input.Span, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        }

        using var http = new HttpClient(new TestApi((request, _) =>
        {
            var partner = request.RequestUri!.AbsolutePath.StartsWith("/partner-api/", StringComparison.Ordinal);
            var expected = partner ? "/partner-api/v1" : $"/developer-api/v1/app-installations/{Id:D}/access-tokens";
            Assert.Equal(Base + expected + (partner ? "/usage" : ""), request.RequestUri.AbsoluteUri);
            OpenApiTests.AssertAssertion(request.Headers.Authorization!.Parameter!, key, jtis, expected);
            return Task.FromResult(Reply(Object(partner ? "PartnerUsage" : "IssuedInstallationAccessToken").ToJsonString()));
        }));
        var app = DeveloperClient.FromSigner("cp_app_test", ClientId, SignAsync, Options(http));
        await app.GetUsageAsync(cancellationToken: timeout.Token);
        await app.GetUsageAsync(cancellationToken: timeout.Token);
        await app.ForInstallation(Id).GetAccessTokenAsync(timeout.Token);
        Assert.Equal(3, jtis.Count);
        Assert.All(tokens, token => Assert.Equal(timeout.Token, token));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FailedOrTruncatedSignatureNeverReachesTransportOrLogs(bool providerFailure)
    {
        using var http = new HttpClient(new TestApi((_, _) => throw new InvalidOperationException("Unexpected HTTP")));
        var app = DeveloperClient.FromSigner("cp_app_test", ClientId,
            (_, _) => providerFailure ? Task.FromException<byte[]>(new Exception(Secret)) : Task.FromResult(new byte[255]),
            Options(http));
        var error = await Assert.ThrowsAsync<CloudPrintSigningException>(() => app.GetUsageAsync());
        Assert.Equal("test-42", error.RequestId);
        Assert.Null(error.InnerException);
        Assert.DoesNotContain(Secret, error.ToString());
    }

    [Fact]
    public async Task CancellationWhileSigningPropagatesWithoutProviderDetails()
    {
        using var pending = new CancellationTokenSource();
        using var http = new HttpClient(new TestApi((_, _) => throw new InvalidOperationException("Unexpected HTTP")));
        var app = DeveloperClient.FromSigner("cp_app_test", ClientId, (_, ct) =>
        {
            pending.Cancel();
            throw new OperationCanceledException(Secret, ct);
        }, Options(http));
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            app.ForInstallation(Id).GetAccessTokenAsync(pending.Token));
        Assert.Equal(pending.Token, error.CancellationToken);
        Assert.DoesNotContain(Secret, error.ToString());
    }
}
