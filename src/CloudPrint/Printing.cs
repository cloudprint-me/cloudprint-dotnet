using System.Text.Json.Serialization;

namespace CloudPrint;

/// <summary>A document available for reuse by ID within this account.</summary>
public sealed class UploadedDocument
{
    /// <summary>Identifier of the uploaded document in this account.</summary>
    public required Guid DocumentId { get; init; }

    /// <summary>Filename supplied at upload.</summary>
    public required string OriginalFilename { get; init; }

    /// <summary>Media type of the uploaded document.</summary>
    public required string MimeType { get; init; }

    /// <summary>PDF or RAW printer commands.</summary>
    public required DocumentFormat DocumentFormat { get; init; }

    /// <summary>Printer language for RAW, or null for PDF.</summary>
    public required RawLanguage? DocumentRawLanguage { get; init; }

    /// <summary>Content length in bytes.</summary>
    public required long SizeBytes { get; init; }
}

/// <summary>A print request and its most recently reported execution state.</summary>
public sealed class PrintJob
{
    /// <summary>Job identifier to persist for status checks.</summary>
    public required Guid PrintJobId { get; init; }

    /// <summary>Identifier of the uploaded document in this account.</summary>
    public required Guid DocumentId { get; init; }

    /// <summary>Media type of the job's source document.</summary>
    public required string DocumentMimeType { get; init; }

    /// <summary>PDF or RAW printer commands.</summary>
    public required DocumentFormat DocumentFormat { get; init; }

    /// <summary>Printer language for RAW, or null for PDF.</summary>
    public required RawLanguage? DocumentRawLanguage { get; init; }

    /// <summary>CloudPrint queue ID used for job submission.</summary>
    public required Guid PrinterId { get; init; }

    /// <summary>Most recently reported state.</summary>
    public required PrintJobStatus Status { get; init; }

    /// <summary>Number of copies requested (1–99).</summary>
    public required int Copies { get; init; }

    /// <summary>Business purpose of the job.</summary>
    public required PrintIntent Intent { get; init; }

    /// <summary>Requested color preference.</summary>
    public required ColorMode ColorMode { get; init; }

    /// <summary>Requested simplex or duplex binding.</summary>
    public required DuplexMode DuplexMode { get; init; }

    /// <summary>Requested media width in millimetres, if specified.</summary>
    public required decimal? MediaWidthMm { get; init; }

    /// <summary>Requested media height in millimetres, if specified.</summary>
    public required decimal? MediaHeightMm { get; init; }

    /// <summary>Resolution in dots per inch.</summary>
    public required int? Dpi { get; init; }

    /// <summary>Requested scaling policy.</summary>
    public required ScaleMode ScaleMode { get; init; }

    /// <summary>Page orientation.</summary>
    public required Orientation Orientation { get; init; }

    /// <summary>Horizontal adjustment in millimetres.</summary>
    [JsonPropertyName("offset_x_mm")]
    public required decimal OffsetXMm { get; init; }

    /// <summary>Vertical adjustment in millimetres.</summary>
    [JsonPropertyName("offset_y_mm")]
    public required decimal OffsetYMm { get; init; }

    /// <summary>Top margin in millimetres.</summary>
    public required decimal MarginTopMm { get; init; }

    /// <summary>Right margin in millimetres.</summary>
    public required decimal MarginRightMm { get; init; }

    /// <summary>Bottom margin in millimetres.</summary>
    public required decimal MarginBottomMm { get; init; }

    /// <summary>Left margin in millimetres.</summary>
    public required decimal MarginLeftMm { get; init; }

    /// <summary>Creation time on the server.</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>Time a computer reserved this job, if applicable.</summary>
    public required DateTimeOffset? ReservedAt { get; init; }

    /// <summary>Time execution started, if applicable.</summary>
    public required DateTimeOffset? StartedAt { get; init; }

    /// <summary>Completion time, if the job has finished.</summary>
    public required DateTimeOffset? CompletedAt { get; init; }

    /// <summary>Explanation reported for a failed job, when available.</summary>
    public required string? FailureReason { get; init; }

    /// <summary>Whether the job has reached a final state, including failure or cancellation.</summary>
    public bool IsTerminal => Status is PrintJobStatus.Printed or PrintJobStatus.Failed or PrintJobStatus.Cancelled;
}
