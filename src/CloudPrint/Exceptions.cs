using System.Net;
using System.Text.Json;

namespace CloudPrint;

/// <summary>Base for API, signing, response and network failures. Local validation and cancellation are separate.</summary>
public abstract class CloudPrintException : Exception
{
    /// <summary>Correlation value from CloudPrint, or the supplied request ID if available.</summary>
    public string? RequestId { get; }

    internal CloudPrintException(string message, string? requestId) : base(message) => RequestId = requestId;
}

/// <summary>The application assertion could not be signed. No request was sent to CloudPrint.</summary>
public sealed class CloudPrintSigningException : CloudPrintException
{
    internal CloudPrintSigningException(string? requestId)
        : base("Could not sign the CloudPrint application assertion.", requestId) { }
}

/// <summary>CloudPrint returned an HTTP error. Log only safe identifiers, never the full response.</summary>
public sealed class CloudPrintApiException : CloudPrintException
{
    /// <summary>HTTP response status.</summary>
    public HttpStatusCode StatusCode { get; }
    /// <summary>Machine-readable category, including OAuth errors.</summary>
    public string? Error { get; }
    /// <summary>Specific API error code, if supplied.</summary>
    public string? ErrorCode { get; }
    /// <summary>Suggested delay before another attempt. Zero is distinct from a missing header.</summary>
    public TimeSpan? RetryAfter { get; }
    /// <summary>Server-provided message or OAuth error description. Treat as untrusted text.</summary>
    public string? Description { get; }
    /// <summary>Structured diagnostics when supplied by the server.</summary>
    public JsonElement? Details { get; }

    internal CloudPrintApiException(HttpResponseMessage response, string? requestId, JsonElement body)
        : base($"CloudPrint returned HTTP {(int)response.StatusCode}.", requestId)
    {
        StatusCode = response.StatusCode;
        var retry = response.Headers.RetryAfter;
        RetryAfter = retry?.Delta;
        if (retry?.Date is { } date)
        {
            var delay = date - DateTimeOffset.UtcNow;
            RetryAfter = delay < TimeSpan.Zero ? TimeSpan.Zero : delay;
        }

        if (body.ValueKind != JsonValueKind.Object)
            return;

        string? Read(string key) => body.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;
        Error = Read("error");
        ErrorCode = Read("error_code");
        Description = Read("message") ?? Read("error_description");
        if (body.TryGetProperty("details", out var details) && details.ValueKind == JsonValueKind.Object)
            Details = details;
    }
}

/// <summary>The server returned an invalid success payload.</summary>
public sealed class CloudPrintResponseException : CloudPrintException
{
    internal CloudPrintResponseException(string? requestId)
        : base("Invalid CloudPrint response.", requestId) { }
}

/// <summary>Transport failure or timeout. A write may already have succeeded.</summary>
public sealed class CloudPrintTransportException : CloudPrintException
{
    /// <summary>Whether the HTTP client timed out.</summary>
    public bool IsTimeout { get; }

    internal CloudPrintTransportException(string? requestId, bool timeout = false)
        : base(timeout ? "CloudPrint request timed out." : "CloudPrint request failed in transit.", requestId)
        => IsTimeout = timeout;
}
