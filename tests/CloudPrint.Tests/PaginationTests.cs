using System.Security.Cryptography;
using System.Text.Json.Nodes;
using static CloudPrint.Tests.TestApi;

namespace CloudPrint.Tests;

public sealed class PaginationTests
{
    [Fact]
    public async Task ManualPageRejectsItsOwnCursorAndReportsTheServerRequestId()
    {
        using var http = new HttpClient(new TestApi((request, _) =>
        {
            Assert.Equal("?limit=100&cursor=a%2Bb%2F%3D", request.RequestUri!.Query);
            var response = Reply("""{"printers":[],"next_cursor":"a+b/="}""");
            response.Headers.Add("X-Request-Id", "looping-page");
            return Task.FromResult(response);
        }));
        var client = CloudPrintClient.FromAccessToken(Token, Options(http));
        var error = await Assert.ThrowsAsync<CloudPrintResponseException>(() => client.ListPrintersAsync(cursor: "a+b/="));
        Assert.Equal("looping-page", error.RequestId);
    }

    [Fact]
    public async Task PrinterEnumerationIsLazyAndBreakNeverPrefetches()
    {
        var reads = 0;
        using var http = new HttpClient(new TestApi((request, _) =>
        {
            Assert.Equal("?limit=3", request.RequestUri!.Query);
            reads++;
            var page = Object("PrinterList");
            page["next_cursor"] = "next";
            return Task.FromResult(Reply(page.ToJsonString()));
        }));
        var client = CloudPrintClient.FromAccessToken(Token, Options(http));
        var printers = client.EnumeratePrintersAsync(3);
        Assert.Equal(0, reads);
        await foreach (var printer in printers)
        {
            Assert.Equal(PrinterId, printer.PrinterId);
            break;
        }
        Assert.Equal(1, reads);
    }

    [Fact]
    public async Task EmptyPageDoesNotEndEnumerationAndCursorIsPreserved()
    {
        var queries = new List<string>();
        using var http = new HttpClient(new TestApi((request, _) =>
        {
            Assert.Equal("/api/v1/agents", request.RequestUri!.AbsolutePath);
            queries.Add(request.RequestUri.Query);
            return Task.FromResult(Reply(queries.Count == 1
                ? """{"agents":[],"next_cursor":"a+b/="}"""
                : Object("AgentList").ToJsonString()));
        }));
        var client = CloudPrintClient.FromAccessToken(Token, Options(http));
        var agents = await client.EnumerateAgentsAsync(1).ToListAsync();
        Assert.Single(agents);
        Assert.Equal(["?limit=1", "?limit=1&cursor=a%2Bb%2F%3D"], queries);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RepeatedNonAdjacentCursorFailsBeforeRevisitingAPage(bool hasServerId)
    {
        var cursors = new Queue<string>(["a", "b", "a"]);
        using var http = new HttpClient(new TestApi((_, _) =>
        {
            var page = Object("PrintJobList");
            page["next_cursor"] = cursors.Dequeue();
            var response = Reply(page.ToJsonString());
            if (hasServerId) response.Headers.Add("X-Request-Id", $"page-{3 - cursors.Count}");
            return Task.FromResult(response);
        }));
        var client = CloudPrintClient.FromAccessToken(Token, Options(http));
        await using var jobs = client.PrintJobs.EnumerateAsync().GetAsyncEnumerator();
        Assert.True(await jobs.MoveNextAsync());
        Assert.True(await jobs.MoveNextAsync());
        var error = await Assert.ThrowsAsync<CloudPrintResponseException>(() => jobs.MoveNextAsync().AsTask());
        Assert.Equal(hasServerId ? "page-3" : "test-42", error.RequestId);
        Assert.Empty(cursors);
    }

    [Fact]
    public async Task CancellationStopsBufferedItemsAndFuturePages()
    {
        var reads = 0;
        using var http = new HttpClient(new TestApi((_, _) =>
        {
            reads++;
            var page = Object("AgentList");
            page["agents"]!.AsArray().Add(Object("Agent"));
            page["next_cursor"] = "next";
            return Task.FromResult(Reply(page.ToJsonString()));
        }));
        var client = CloudPrintClient.FromAccessToken(Token, Options(http));
        using var stop = new CancellationTokenSource();
        await using var agents = client.EnumerateAgentsAsync().GetAsyncEnumerator(stop.Token);
        Assert.True(await agents.MoveNextAsync());
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => agents.MoveNextAsync().AsTask());
        Assert.Equal(1, reads);
    }

    [Fact]
    public async Task WithCancellationInterruptsInFlightPage()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var http = new HttpClient(new TestApi(async (_, ct) =>
        {
            await stop.CancelAsync();
            ct.ThrowIfCancellationRequested();
            return Printers();
        }));
        var client = CloudPrintClient.FromAccessToken(Token, Options(http));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var printer in client.EnumeratePrintersAsync().WithCancellation(stop.Token))
                Assert.Fail(printer.Name);
        });
    }

    [Fact]
    public async Task ManagedPagesRetainRelationshipAndUseFreshAssertions()
    {
        using var key = RSA.Create(2048);
        var jtis = new HashSet<Guid>();
        var paths = new List<string>();
        using var http = new HttpClient(new TestApi((request, _) =>
        {
            OpenApiTests.AssertAssertion(request.Headers.Authorization!.Parameter!, key, jtis, "/partner-api/v1");
            paths.Add(request.RequestUri!.PathAndQuery);
            var result = Object(request.RequestUri.Segments[^1] switch
            {
                "agents" => "PartnerManagedAgentPage",
                "agent-enrollments" => "PartnerAgentEnrollmentPage",
                _ => "PartnerManagedAccountPage"
            });
            if (paths.Count % 2 == 1) result["next_cursor"] = AccountId.ToString();
            return Task.FromResult(Reply(result.ToJsonString()));
        }));
        var accounts = new DeveloperClient("cp_app_test", ClientId, key, Options(http)).ManagedAccounts;
        Assert.Equal(2, (await accounts.EnumerateAsync(1).ToListAsync()).Count);
        Assert.Equal(2, (await accounts.EnumerateAgentsAsync(Id, 1).ToListAsync()).Count);
        Assert.Equal(2, (await accounts.EnumerateInvitationsAsync(Id, 1).ToListAsync()).Count);
        var expected = new[] { "", $"/{Id}/agents", $"/{Id}/agent-enrollments" }
            .SelectMany(suffix => new[] { "", $"&cursor={AccountId}" }
                .Select(query => $"/partner-api/v1/accounts{suffix}?limit=1{query}"));
        Assert.Equal(expected, paths);
    }

    [Theory]
    [InlineData(null, "bad-cursor")]
    [InlineData("shop+a", "12345678-abcd-40ef-abcd-0123456789ab")]
    public async Task InvalidManagedContinuationIsAResponseError(string? filter, string cursor)
    {
        using var key = RSA.Create(2048);
        using var http = new HttpClient(new TestApi((request, _) =>
        {
            if (filter != null) Assert.Contains("external_customer_id=shop%2Ba", request.RequestUri!.Query);
            var result = new JsonObject { ["data"] = new JsonArray(), ["next_cursor"] = cursor };
            return Task.FromResult(Reply(result.ToJsonString()));
        }));
        var accounts = new DeveloperClient("cp_app_test", ClientId, key, Options(http)).ManagedAccounts;
        await Assert.ThrowsAsync<CloudPrintResponseException>(() =>
            accounts.EnumerateAsync(externalCustomerId: filter).ToListAsync().AsTask());
    }
}
