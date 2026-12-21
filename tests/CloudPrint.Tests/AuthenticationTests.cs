using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using static CloudPrint.Tests.TestApi;

namespace CloudPrint.Tests;

public sealed class AuthenticationTests
{
    [Fact]
    public async Task ConcurrentColdStartAndLateUnauthorizedShareOneRefresh()
    {
        const int count = 12;
        var issued = 0;
        var firstWave = 0;
        var allStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var refreshed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var http = new HttpClient(new TestApi(async (request, ct) =>
        {
            if (request.Headers.Authorization == null)
            {
                var generation = Interlocked.Increment(ref issued);
                await Task.Yield();
                return OAuth($"token-{generation}");
            }
            if (request.Headers.Authorization.Parameter == "token-1")
            {
                var index = Interlocked.Increment(ref firstWave);
                if (index == count) allStarted.SetResult();
                await allStarted.Task.WaitAsync(ct);
                if (index != 1) await refreshed.Task.WaitAsync(ct);
                return Reply("", 401);
            }
            Assert.Equal("token-2", request.Headers.Authorization.Parameter);
            refreshed.TrySetResult();
            return Printers();
        }));
        var client = new CloudPrintClient(ClientId, Secret, options: Options(http));
        await Task.WhenAll(Enumerable.Range(0, count).Select(_ => client.ListPrintersAsync(cancellationToken: timeout.Token)));
        Assert.Equal(2, issued);
        Assert.Equal(count, firstWave);
    }

    [Fact]
    public async Task CancellingAWaiterDoesNotCancelTheRefreshOrLeaveTheGateLocked()
    {
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var http = new HttpClient(new TestApi(async (_, ct) =>
        {
            await pending.Task.WaitAsync(ct);
            return OAuth();
        }));
        var client = new CloudPrintClient(ClientId, Secret, options: Options(http));
        var active = client.GetAccessTokenAsync();
        using var ct = new CancellationTokenSource();
        var waiter = client.GetAccessTokenAsync(ct.Token);
        await ct.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiter);
        pending.SetResult();
        Assert.Same(await active, await client.GetAccessTokenAsync());
    }

    [Fact]
    public async Task RequestCancellationReleasesTokenGate()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var http = new HttpClient(new TestApi(async (_, ct) =>
        {
            if (started.TrySetResult()) await Task.Delay(Timeout.Infinite, ct);
            return OAuth();
        }));
        var client = new CloudPrintClient(ClientId, Secret, options: Options(http));
        using var ct = new CancellationTokenSource();
        var pending = client.ListPrintersAsync(cancellationToken: ct.Token);
        await started.Task;
        await ct.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.Equal(Token, (await client.GetAccessTokenAsync()).GetValue());
    }

    [Fact]
    public async Task ShortLivedTokenIsNotReusedAndTwoUnauthorizedResponsesStopTheLoop()
    {
        var issued = 0;
        var reads = 0;
        using var http = new HttpClient(new TestApi((request, _) =>
        {
            if (request.Headers.Authorization == null)
                return Task.FromResult(OAuth($"token-{++issued}", issued == 1 ? 10 : 3600));
            reads++;
            return Task.FromResult(Reply("", 401));
        }));
        var client = new CloudPrintClient(ClientId, Secret, options: Options(http));
        await client.GetAccessTokenAsync();
        await Assert.ThrowsAsync<CloudPrintApiException>(() => client.ListPrintersAsync());
        Assert.Equal(2, reads);
        Assert.Equal("token-4", (await client.GetAccessTokenAsync()).GetValue());
    }

    [Theory]
    [InlineData("account_id")]
    [InlineData("installation_id")]
    [InlineData("permissions")]
    [InlineData("token_type")]
    [InlineData("access_token")]
    [InlineData("expires_in")]
    public async Task RejectsInvalidInstallationTokenBeforeCallingPrintApi(string field)
    {
        using var key = RSA.Create(2048);
        using var http = new HttpClient(new TestApi((request, _) =>
        {
            Assert.StartsWith("/developer-api/", request.RequestUri!.AbsolutePath);
            var result = Object("IssuedInstallationAccessToken");
            result[field] = field switch
            {
                "permissions" => new JsonArray("printers:read", "print_jobs:write"),
                "token_type" => "Basic",
                "access_token" => "broken\r\ntoken",
                "expires_in" => 0,
                _ => ClientId.ToString()
            };
            return Task.FromResult(Reply(result.ToJsonString()));
        }));
        var client = new DeveloperClient("cp_app_test", ClientId, key, Options(http))
            .ForInstallation(Id, [Permission.PrintersRead], AccountId);
        await Assert.ThrowsAsync<CloudPrintResponseException>(() => client.ListPrintersAsync());
    }

    [Fact]
    public async Task InstallationTokensAreScopedAndAccountCannotChangeDuringRefresh()
    {
        using var key = RSA.Create(2048);
        var issued = 0;
        using var http = new HttpClient(new TestApi(async (request, ct) =>
        {
            if (request.RequestUri!.AbsolutePath.StartsWith("/api/", StringComparison.Ordinal))
            {
                Assert.Equal("token-1", request.Headers.Authorization?.Parameter);
                return Reply("", 401);
            }
            var json = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!;
            var result = Object("IssuedInstallationAccessToken");
            result["installation_id"] = request.RequestUri!.Segments[^2].TrimEnd('/');
            result["permissions"] = json["permissions"]?.DeepClone() ?? new JsonArray("printers:read");
            result["access_token"] = $"token-{++issued}";
            if (issued == 4) result["account_id"] = ClientId.ToString();
            return Reply(result.ToJsonString());
        }));
        var app = new DeveloperClient("cp_app_test", ClientId, key, Options(http));
        var requested = new[] { Permission.PrintersRead };
        var first = app.ForInstallation(Id, requested);
        requested[0] = Permission.PrintJobsWrite;
        var token = await first.GetAccessTokenAsync();
        Assert.Equal(Permission.PrintersRead, Assert.Single(token.Permissions));
        Assert.Equal("token-2", (await app.ForInstallation(Id, requested).GetAccessTokenAsync()).GetValue());
        Assert.Equal("token-3", (await app.ForInstallation(PrinterId).GetAccessTokenAsync()).GetValue());
        Assert.Same(token, await first.GetAccessTokenAsync());
        await Assert.ThrowsAsync<CloudPrintResponseException>(() => first.ListPrintersAsync());
    }

    [Fact]
    public void ConsentAndCallbacksPreserveOpaqueValuesAndDistinguishOutcomes()
    {
        using var key = RSA.Create(2048);
        var app = new DeveloperClient("cp_app_test", ClientId, key);
        var redirect = new Uri("https://Shop.example/callback?a=1&b=a%2Bb");
        var url = app.GetAuthorizationUrl(redirect, "a+b =",
            [Permission.AgentsRead, Permission.PrintJobsWrite, Permission.AgentsRead]);
        Assert.Equal("https://my.cloudprint.me/app/installations/new?client_id=cp_app_test&redirect_uri=" +
            Uri.EscapeDataString(redirect.OriginalString) + "&state=a%2Bb%20%3D&permissions=agents%3Aread%20print_jobs%3Awrite",
            url.AbsoluteUri);
        foreach (var action in new[] { "installed", "permissions_updated" })
            Assert.Equal(Id, CloudPrintCallback.ParseInstallation(
                $"?state=a%2Bb+%3D&setup_action={action}&installation_id={Id.ToString().ToUpperInvariant()}", "a+b ="));
        Assert.Null(CloudPrintCallback.ParseInstallation("setup_action=cancelled&state=a", "a"));
        Assert.Null(CloudPrintCallback.ParseOnboarding("result=expired&state=b", "b"));
        Assert.Equal(Id, CloudPrintCallback.ParseOnboarding($"result=ready&state=b&agent_id={Id}", "b"));
        Assert.NotEqual(CloudPrintCallback.CreateState(), CloudPrintCallback.CreateState());
        var onboarding = new Onboarding(new("http://[::1]:8000/callback"), "sensitive");
        Assert.DoesNotContain("sensitive", JsonSerializer.Serialize(onboarding));
    }

    [Theory]
    [InlineData("state=x&result=ready")]
    [InlineData("state=x&state=y&result=expired")]
    [InlineData("state=x&%73tate=x&setup_action=cancelled")]
    [InlineData("state=x&setup_action=installed&installation_id=invalid")]
    [InlineData("state=x&result=other")]
    [InlineData("state=wrong&setup_action=cancelled")]
    [InlineData("state=wrong&result=expired")]
    [InlineData("result=expired")]
    public void InvalidCallbacksFailClosed(string query)
    {
        Assert.Throws<ArgumentException>(() => CloudPrintCallback.ParseInstallation(query, "x"));
        Assert.Throws<ArgumentException>(() => CloudPrintCallback.ParseOnboarding(query, "x"));
    }

    [Theory]
    [InlineData("https://customer.example/callback?%73tate=x")]
    [InlineData("https://customer.example/callback?result=ready")]
    [InlineData("https://customer.example/callback?agent_id=")]
    [InlineData("https://customer.example/callback?state%5B%5D=value")]
    [InlineData("https://customer.example/callback?agent.id=alias")]
    [InlineData("https://customer.example/callback/*")]
    [InlineData("http://127.1/callback")]
    [InlineData("https://customer.example/callback#fragment")]
    [InlineData("http://192.168.1.1/callback")]
    public void RejectsReservedOrInsecureCallbacks(string url) =>
        Assert.Throws<ArgumentException>(() => new Onboarding(new(url), "state"));
}

public sealed class ClientIsolationTests
{
    [Fact]
    public async Task PublicDownloadsNeverUseAmbientAuthorization()
    {
        string? received = null;
        using var http = new HttpClient(new TestApi((request, _) =>
        {
            received = request.Headers.Authorization?.Parameter;
            return Task.FromResult(Reply(Object("PublicAgentReleaseCatalog").ToJsonString()));
        }));
        http.DefaultRequestHeaders.Authorization = new("Bearer", Token);
        await Assert.ThrowsAsync<ArgumentException>(() => new DownloadsClient(Options(http)).GetReleasesAsync());
        Assert.Null(received);
        Assert.Equal(Token, http.DefaultRequestHeaders.Authorization.Parameter);
    }

    [Fact]
    public async Task AccountScopesAreCapturedAndUnexpectedGrantsRejected()
    {
        using var http = new HttpClient(new TestApi(async (request, ct) =>
        {
            var form = await request.Content!.ReadAsStringAsync(ct);
            Assert.Contains("scope=agents%3Aread+printers%3Aread", form);
            return OAuth();
        }));
        Permission[] scopes = [Permission.PrintersRead, Permission.AgentsRead];
        var client = new CloudPrintClient(ClientId, Secret, scopes, Options(http));
        scopes[1] = Permission.PrintersRead;
        await Assert.ThrowsAsync<CloudPrintResponseException>(() => client.GetAccessTokenAsync());
    }

    [Fact]
    public async Task IdempotentProvisioningRetryUsesNewAssertionAndOriginalBody()
    {
        using var key = RSA.Create(2048);
        var bodies = new List<string>();
        var tokens = new List<string>();
        using var http = new HttpClient(new TestApi(async (request, ct) =>
        {
            Assert.Equal("provision-1", Assert.Single(request.Headers.GetValues("Idempotency-Key")));
            bodies.Add(await request.Content!.ReadAsStringAsync(ct));
            tokens.Add(request.Headers.Authorization!.Parameter!);
            if (tokens.Count == 1) throw new HttpRequestException("Response lost");
            var account = Object("PartnerManagedAccount");
            account["external_customer_id"] = "tenant";
            return Reply(account.ToJsonString());
        }));
        var app = new DeveloperClient("cp_app_test", ClientId, key, Options(http));
        var onboarding = new Onboarding(new("https://app.example/callback"), CloudPrintCallback.CreateState());
        Task<ManagedAccount> Provision() => app.ManagedAccounts.CreateAsync("tenant", "Shop", onboarding, "provision-1");
        await Assert.ThrowsAsync<CloudPrintTransportException>(Provision);
        Assert.Equal(Link, (await Provision()).GetOnboardingUrl());
        Assert.Equal(2, tokens.Count);
        Assert.NotEqual(tokens[0], tokens[1]);
        Assert.Equal(bodies[0], bodies[1]);
        Assert.DoesNotContain("permissions", bodies[0]);
    }
}
