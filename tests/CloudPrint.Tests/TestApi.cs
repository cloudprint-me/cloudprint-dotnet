using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace CloudPrint.Tests;

internal sealed class TestApi(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
    : HttpMessageHandler
{
    internal static readonly Guid ClientId = Guid.Parse("39b5db48-fba7-4e8d-a5a2-f3b4df8f3c70");
    internal static readonly Guid Id = Guid.Parse("12345678-abcd-40ef-abcd-0123456789ab");
    internal static readonly Guid AccountId = Guid.Parse("01234567-cdef-44ab-abcd-123456789abc");
    internal static readonly Guid PrinterId = Guid.Parse("aaaaaaa1-bbbb-4444-baab-aaaaaaaaaaaa");
    internal const string Link = "https://connect.example/start#token=one-time%2Bvalue";
    internal const string Secret = "synthetic+secret &";
    internal const string Base = "https://api.example";
    internal const string Token = "synthetic-token";

    internal static CloudPrintOptions Options(HttpClient http) => new()
    {
        HttpClient = http,
        ApiOrigin = new(Base),
        RequestId = "test-42"
    };

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        send(request, cancellationToken);

    internal static HttpResponseMessage Reply(string json, int status = 200) =>
        new((HttpStatusCode)status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    internal static HttpResponseMessage OAuth(string token = Token, int expires = 3600) =>
        Reply($$"""{"token_type":"Bearer","access_token":"{{token}}","scope":"printers:read","expires_in":{{expires}}}""");

    internal static HttpResponseMessage Printers() => Reply("""{"printers":[],"next_cursor":null}""");

    internal static JsonObject Object(string schema) => (JsonObject)Contract.Sample(Contract.Schemas[schema]!)!;
}

// Resolve examples from the same local contract that defines the operation inventory.
// Explicit overrides supply domain-valid identities and distinguish the two authorization modes.
internal static class Contract
{
    private static readonly JsonNode Spec = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "openapi.json")))!;
    internal static JsonObject Schemas => Spec["components"]!["schemas"]!.AsObject();
    internal static JsonObject Paths => Spec["paths"]!.AsObject();

    internal static JsonNode Resolve(JsonNode schema) => schema["$ref"] is { } reference
        ? Schemas[reference.ToString().Split('/')[^1]]! : schema;

    internal static JsonNode? Sample(JsonNode schema, string? field = null)
    {
        schema = Resolve(schema);
        if (schema["allOf"] is JsonArray parts)
        {
            var result = new JsonObject();
            foreach (var part in parts)
                foreach (var (key, value) in Sample(part!)!.AsObject())
                    result.Add(key, value?.DeepClone());
            return result;
        }
        if (field is "agent_onboarding_url") return TestApi.Link;
        if (field is "access_token") return TestApi.Token;
        if (field is "token_type") return "Bearer";
        if (field is "expires_in") return 3600;
        if (field is "scope") return "printers:read";
        if (field is "scopes" or "permissions") return new JsonArray("printers:read");
        if (field is "account_id" or "cloudprint_account_id") return TestApi.AccountId.ToString();
        if (field is "client_app_id") return TestApi.ClientId.ToString();
        if (field is "printer_id") return TestApi.PrinterId.ToString();
        if (field is "document_raw_language" or "next_cursor" or "failure_reason") return null;
        if (field is "sha256") return new string('a', 64);
        if (field is "period") return "2026-03";
        if (field is "download_url") return "/agent-download-api/v1/installers/setup.exe";
        if (field is "dpi") return 203;
        if (schema["enum"] is JsonArray values) return values[0]!.DeepClone();
        if (schema["format"]?.ToString() == "uuid") return TestApi.Id.ToString();
        if (schema["format"]?.ToString() == "date-time") return "2026-03-01T12:00:00+00:00";
        var type = schema["type"]!;
        switch ((type is JsonArray ? type[0] : type)!.ToString())
        {
            case "object":
                var obj = new JsonObject();
                foreach (var (key, prop) in schema["properties"]!.AsObject())
                    obj.Add(key, Sample(prop!, key));
                return obj;
            case "array": return new JsonArray(Sample(schema["items"]!));
            case "boolean": return true;
            case "integer": return 1;
            case "number": return 1.5;
            case "string": return "sample";
            default: throw new InvalidDataException(field);
        }
    }

    internal static void Check(JsonNode schema, JsonNode value)
    {
        schema = Resolve(schema);
        if (schema["enum"] is JsonArray values)
            Assert.Contains(values, item => JsonNode.DeepEquals(item, value));
        if (schema["properties"] is JsonObject fields)
        {
            if (schema["required"] is JsonArray required)
                foreach (var key in required)
                    Assert.NotNull(value[key!.ToString()]);
            foreach (var (key, data) in value.AsObject())
            {
                Assert.True(fields.ContainsKey(key), $"Unknown request field {key}");
                Assert.NotNull(data);
                Check(fields[key]!, data);
            }
        }
        else if (schema["items"] != null)
        {
            foreach (var item in value.AsArray())
                Check(schema["items"]!, item!);
        }
        else
        {
            var type = schema["type"]!;
            var kind = (type is JsonArray ? type[0] : type)!.ToString();
            if (kind == "string")
                Assert.Equal(System.Text.Json.JsonValueKind.String, value.GetValueKind());
            if (schema["format"]?.ToString() == "uuid")
                Assert.Equal(Guid.Parse(value.ToString()).ToString("D"), value.ToString());
            if (kind is "integer" or "number")
            {
                var number = value.GetValue<decimal>();
                if (kind == "integer") Assert.Equal(decimal.Truncate(number), number);
                if (schema["minimum"] != null) Assert.True(number >= schema["minimum"]!.GetValue<decimal>());
                if (schema["maximum"] != null) Assert.True(number <= schema["maximum"]!.GetValue<decimal>());
            }
        }
    }
}
