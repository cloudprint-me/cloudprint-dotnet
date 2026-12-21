using System.Security.Cryptography;
using System.Text.Json.Nodes;
using static CloudPrint.Tests.TestApi;

namespace CloudPrint.Tests;

public sealed class ResponseTests
{
    [Theory]
    [InlineData("language_profiles")]
    [InlineData("supported_media_sizes")]
    [InlineData("supported_feed_types")]
    [InlineData("supported_commands")]
    [InlineData("compression_modes")]
    public async Task PrinterCapabilitiesRejectNullEntries(string field)
    {
        var page = Object("PrinterList");
        var capabilities = page["printers"]![0]!["capabilities"]!;
        var parent = field is "supported_commands" or "compression_modes"
            ? capabilities["language_profiles"]![0]! : capabilities;
        parent[field]![0] = null;
        using var http = new HttpClient(new TestApi((_, _) => Task.FromResult(Reply(page.ToJsonString()))));
        var client = CloudPrintClient.FromAccessToken(Token, Options(http));
        var error = await Assert.ThrowsAsync<CloudPrintResponseException>(() => client.ListPrintersAsync());
        Assert.Equal("test-42", error.RequestId);
    }

    [Theory]
    [InlineData("releases")]
    [InlineData("installers")]
    public async Task ReleaseCatalogRejectsNullEntries(string field)
    {
        var catalog = Object("PublicAgentReleaseCatalog");
        var parent = field == "releases" ? catalog : catalog["releases"]![0]!;
        parent[field]![0] = null;
        using var http = new HttpClient(new TestApi((_, _) => Task.FromResult(Reply(catalog.ToJsonString()))));
        var error = await Assert.ThrowsAsync<CloudPrintResponseException>(() =>
            new DownloadsClient(Options(http)).GetReleasesAsync());
        Assert.Equal("test-42", error.RequestId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExactLookupAcceptsTrimmedCustomerOrEmptyPage(bool found)
    {
        using var key = RSA.Create(2048);
        using var http = new HttpClient(new TestApi((_, _) =>
        {
            var page = Object("PartnerManagedAccountPage");
            if (found) page["data"]![0]!["external_customer_id"] = "shop";
            else page["data"] = new JsonArray();
            return Task.FromResult(Reply(page.ToJsonString()));
        }));
        var accounts = new DeveloperClient("cp_app_test", ClientId, key, Options(http)).ManagedAccounts;
        var result = await accounts.EnumerateAsync(externalCustomerId: " shop ").SingleOrDefaultAsync();
        Assert.Equal(found ? "shop" : null, result?.ExternalCustomerId);
    }

    [Theory]
    [InlineData("provision")]
    [InlineData("lookup")]
    [InlineData("duplicate")]
    public async Task ManagedCustomerResultMustMatchOneRequestedTenant(string operation)
    {
        using var key = RSA.Create(2048);
        var requests = 0;
        using var http = new HttpClient(new TestApi((_, _) =>
        {
            requests++;
            if (operation == "provision")
            {
                var account = Object("PartnerManagedAccount");
                account["external_customer_id"] = "other-shop";
                return Task.FromResult(Reply(account.ToJsonString(), 201));
            }
            var page = Object("PartnerManagedAccountPage");
            var result = page["data"]![0]!;
            result["external_customer_id"] = operation == "duplicate" ? "shop" : "other-shop";
            if (operation == "duplicate") page["data"]!.AsArray().Add(result.DeepClone());
            return Task.FromResult(Reply(page.ToJsonString()));
        }));
        var accounts = new DeveloperClient("cp_app_test", ClientId, key, Options(http)).ManagedAccounts;
        var error = await Assert.ThrowsAsync<CloudPrintResponseException>(() => operation == "provision"
            ? accounts.CreateAsync("shop", "Shop", new Onboarding(new("https://app.example/return"), "state"), "saved")
            : accounts.ListAsync(externalCustomerId: "shop"));
        Assert.Equal("test-42", error.RequestId);
        Assert.DoesNotContain(Link, error.ToString());
        Assert.Equal(1, requests);
    }

    [Theory]
    [InlineData(200)]
    [InlineData(202)]
    public async Task RevocationRequiresExplicitConfirmation(int status)
    {
        using var key = RSA.Create(2048);
        using var http = new HttpClient(new TestApi((_, _) => Task.FromResult(Reply("", status))));
        var accounts = new DeveloperClient("cp_app_test", ClientId, key, Options(http)).ManagedAccounts;
        var error = await Assert.ThrowsAsync<CloudPrintResponseException>(() => accounts.RevokeAgentAsync(Id, PrinterId));
        Assert.Equal("test-42", error.RequestId);
        await Assert.ThrowsAsync<CloudPrintResponseException>(() => accounts.RevokeInvitationAsync(Id, PrinterId));
    }

    [Fact]
    public async Task AccountContextMustIdentifyTheConfiguredOAuthClient()
    {
        var context = Object("ApiClientContext");
        context["installation_id"] = null;
        context["client_app_id"] = ClientId.ToString();
        using var http = new HttpClient(new TestApi((request, _) => Task.FromResult(
            request.Headers.Authorization == null ? OAuth() : Reply(context.ToJsonString()))));
        var client = new CloudPrintClient(ClientId, Secret, options: Options(http));
        Assert.Equal(AccountId, (await client.GetMeAsync()).AccountId);
        context["client_app_id"] = Id.ToString();
        await Assert.ThrowsAsync<CloudPrintResponseException>(() => client.GetMeAsync());
    }

    [Theory]
    [InlineData("pending")]
    [InlineData("claimed")]
    [InlineData("expired")]
    [InlineData("revoked")]
    public async Task ExistingInvitationCanLeavePendingState(string status)
    {
        using var key = RSA.Create(2048);
        var result = Object("PartnerAgentEnrollment");
        result["status"] = status;
        if (status != "claimed") result["agent_id"] = null;
        using var http = new HttpClient(new TestApi((_, _) => Task.FromResult(Reply(result.ToJsonString()))));
        var accounts = new DeveloperClient("cp_app_test", ClientId, key, Options(http)).ManagedAccounts;
        var invitation = await accounts.GetInvitationAsync(Id, Id);
        Assert.Equal(status, invitation.Status.ToString().ToLowerInvariant());
        Assert.Equal(status == "claimed" ? Id : (Guid?)null, invitation.AgentId);
    }

    [Fact]
    public async Task InstallationIdentityMustMatchTokenAndContext()
    {
        using var key = RSA.Create(2048);
        var context = Object("ApiClientContext");
        context["authorization_mode"] = "app_installation";
        using var http = new HttpClient(new TestApi((request, _) => Task.FromResult(Reply(
            request.RequestUri!.AbsolutePath == "/api/v1/me" ? context.ToJsonString() :
                Object("IssuedInstallationAccessToken").ToJsonString()))));
        var client = new DeveloperClient("cp_app_test", ClientId, key, Options(http)).ForInstallation(Id);
        Assert.Equal(AccountId, (await client.GetMeAsync()).AccountId);
        context["account_id"] = PrinterId.ToString();
        await Assert.ThrowsAsync<CloudPrintResponseException>(() => client.GetMeAsync());
    }

    [Fact]
    public async Task InvalidCompoundStatusIsNeverReportedAsPrinted()
    {
        var job = Object("PrintJob");
        job["status"] = "reserved,printing";
        using var http = new HttpClient(new TestApi((request, _) => Task.FromResult(
            request.Headers.Authorization == null ? OAuth() : Reply(job.ToJsonString()))));
        var client = new CloudPrintClient(ClientId, Secret, options: Options(http));
        await Assert.ThrowsAsync<CloudPrintResponseException>(() => client.PrintJobs.GetAsync(Id));
    }

    [Fact]
    public async Task MissingInstallationPermissionsCannotAuthorizeRequests()
    {
        using var key = RSA.Create(2048);
        var result = Object("IssuedInstallationAccessToken");
        result["permissions"] = new JsonArray();
        using var http = new HttpClient(new TestApi((_, _) => Task.FromResult(Reply(result.ToJsonString()))));
        var client = new DeveloperClient("cp_app_test", ClientId, key, Options(http)).ForInstallation(Id);
        await Assert.ThrowsAsync<CloudPrintResponseException>(() => client.GetAccessTokenAsync());
    }

    [Fact]
    public async Task PartialInstallerIsNotACompleteDownload()
    {
        using var http = new HttpClient(new TestApi((_, _) => Task.FromResult(Reply("partial", 206))));
        using var output = new MemoryStream();
        await Assert.ThrowsAsync<CloudPrintResponseException>(() =>
            new DownloadsClient(Options(http)).DownloadAsync("setup.pkg", output));
        Assert.Equal(0, output.Length);
    }
}
