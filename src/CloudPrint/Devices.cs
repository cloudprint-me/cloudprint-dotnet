namespace CloudPrint;

/// <summary>A queue on a connected computer, including reported capabilities and status.</summary>
public sealed class Printer
{
    /// <summary>CloudPrint queue ID used for job submission.</summary>
    public required Guid PrinterId { get; init; }

    /// <summary>Identifier of the associated computer.</summary>
    public required Guid AgentId { get; init; }

    /// <summary>Queue identifier on the connected computer.</summary>
    public required string LocalIdentifier { get; init; }

    /// <summary>Display name.</summary>
    public required string Name { get; init; }

    /// <summary>Most recently reported state.</summary>
    public required PrinterStatus Status { get; init; }

    /// <summary>Most recent reported activity, if known.</summary>
    public required DateTimeOffset? LastSeenAt { get; init; }

    /// <summary>Display name of the computer exposing this queue.</summary>
    public required string? AgentName { get; init; }

    /// <summary>Hostname of the computer exposing the queue.</summary>
    public required string? AgentHostname { get; init; }

    /// <summary>Connectivity or revocation status of the computer.</summary>
    public required AgentStatus? AgentStatus { get; init; }

    /// <summary>Last contact with the computer exposing the queue.</summary>
    public required DateTimeOffset? AgentLastSeenAt { get; init; }

    /// <summary>Driver and printer features reported for this queue.</summary>
    public required PrinterCapabilities Capabilities { get; init; }

    /// <summary>Native queue and default media configuration.</summary>
    public required PrinterEndpoint Endpoint { get; init; }

    /// <summary>Latest spooler observation, independent of physical output.</summary>
    public required PrinterStatusEvidence StatusEvidence { get; init; }
}

/// <summary>Print settings supported by the backend and driver.</summary>
public sealed class PrinterCapabilities
{
    /// <summary>Native print backend on the connected computer.</summary>
    public required PrinterBackend Backend { get; init; }

    /// <summary>RAW languages with their reported command and bitmap limits.</summary>
    public required IReadOnlyList<LanguageProfile> LanguageProfiles { get; init; }

    /// <summary>Whether custom dimensions can be requested.</summary>
    public required bool SupportsCustomMedia { get; init; }

    /// <summary>Whether page orientation is configurable.</summary>
    public required bool SupportsOrientation { get; init; }

    /// <summary>Whether the backend supports multiple copies.</summary>
    public required bool SupportsCopies { get; init; }

    /// <summary>Whether double-sided printing is supported.</summary>
    public required bool SupportsDuplex { get; init; }

    /// <summary>Whether the queue supports color printing.</summary>
    public required bool SupportsColor { get; init; }

    /// <summary>Whether the backend can scale the document.</summary>
    public required bool SupportsScaling { get; init; }

    /// <summary>Whether the output can be shifted horizontally or vertically.</summary>
    public required bool SupportsOffsets { get; init; }

    /// <summary>Whether the backend reports a printable area.</summary>
    public required bool SupportsPrintableArea { get; init; }

    /// <summary>Supported resolutions in dots per inch.</summary>
    public required IReadOnlyList<int> SupportedDpi { get; init; }

    /// <summary>Available media dimensions.</summary>
    public required IReadOnlyList<MediaSize> SupportedMediaSizes { get; init; }

    /// <summary>Paper feed options.</summary>
    public required IReadOnlyList<string> SupportedFeedTypes { get; init; }

    /// <summary>Lowest supported darkness setting.</summary>
    public required int? DarknessMin { get; init; }

    /// <summary>Highest supported darkness setting.</summary>
    public required int? DarknessMax { get; init; }

    /// <summary>Lowest supported speed setting.</summary>
    public required int? SpeedMin { get; init; }

    /// <summary>Highest supported speed setting.</summary>
    public required int? SpeedMax { get; init; }
}

/// <summary>Commands and limits reported for one RAW language.</summary>
public sealed class LanguageProfile
{
    /// <summary>RAW command language.</summary>
    public required RawLanguage Language { get; init; }

    /// <summary>Version reported by the service.</summary>
    public required string? Version { get; init; }

    /// <summary>RAW commands supported by the device.</summary>
    public required IReadOnlyList<string> SupportedCommands { get; init; }

    /// <summary>Maximum bitmap width in dots, if known.</summary>
    public required int? MaxBitmapWidthDots { get; init; }

    /// <summary>Maximum bitmap height in dots, if known.</summary>
    public required int? MaxBitmapHeightDots { get; init; }

    /// <summary>Bitmap compression modes for this printer language.</summary>
    public required IReadOnlyList<string> CompressionModes { get; init; }

    /// <summary>Text encoding expected by this language profile.</summary>
    public required string? Codepage { get; init; }
}

/// <summary>Paper or label dimensions in millimetres.</summary>
public sealed class MediaSize
{
    /// <summary>Media width in millimetres.</summary>
    public required decimal WidthMm { get; init; }

    /// <summary>Media height in millimetres.</summary>
    public required decimal HeightMm { get; init; }
}

/// <summary>Driver, connection and dispatch information for a queue.</summary>
public sealed class PrinterEndpoint
{
    /// <summary>Whether the operating system provides a native print path.</summary>
    public required bool SystemPrintAvailable { get; init; }

    /// <summary>Whether the queue can receive RAW printer commands.</summary>
    public required bool RawPassthroughAvailable { get; init; }

    /// <summary>Known queue configuration problem, if any.</summary>
    public required ConfigurationIssue? ConfigurationIssue { get; init; }

    /// <summary>Operating system of the connected computer.</summary>
    public required string? Os { get; init; }

    /// <summary>Installed driver name.</summary>
    public required string? DriverName { get; init; }

    /// <summary>Port assigned to the queue.</summary>
    public required string? PortName { get; init; }

    /// <summary>Print processor registered for this queue.</summary>
    public required string? PrintProcessor { get; init; }

    /// <summary>Spooler data type.</summary>
    public required string? DataType { get; init; }

    /// <summary>Connection type reported by the operating system.</summary>
    public required string? ConnectionType { get; init; }

    /// <summary>Identifier of the default media configuration.</summary>
    public required string? DefaultMediaProfileId { get; init; }

    /// <summary>Default media dimensions and rendering settings.</summary>
    public required MediaProfile? DefaultMediaProfile { get; init; }
}

/// <summary>Default media settings reported for the queue.</summary>
public sealed class MediaProfile
{
    /// <summary>Media width in millimetres.</summary>
    public required decimal WidthMm { get; init; }

    /// <summary>Media height in millimetres.</summary>
    public required decimal HeightMm { get; init; }

    /// <summary>Resolution in dots per inch.</summary>
    public required int Dpi { get; init; }

    /// <summary>Page orientation.</summary>
    public required Orientation Orientation { get; init; }

    /// <summary>Default paper feed setting.</summary>
    public required string? FeedType { get; init; }

    /// <summary>Default print darkness.</summary>
    public required int? Darkness { get; init; }

    /// <summary>Default printer speed setting.</summary>
    public required int? Speed { get; init; }
}

/// <summary>Queue observations from the operating system. These do not confirm physical output.</summary>
public sealed class PrinterStatusEvidence
{
    /// <summary>Origin of the latest queue observation.</summary>
    public required StatusSource Source { get; init; }

    /// <summary>Conditions observed by the operating system.</summary>
    public required IReadOnlyList<StatusReason> Reasons { get; init; }

    /// <summary>Whether the operating system is accepting new jobs, if known.</summary>
    public bool? AcceptingJobs { get; init; }

    /// <summary>Number of queued jobs observed by the spooler, if known.</summary>
    public int? QueuedJobs { get; init; }
}

/// <summary>A computer connected to this account.</summary>
public sealed class Agent
{
    /// <summary>Identifier of the associated computer.</summary>
    public required Guid AgentId { get; init; }

    /// <summary>Display name.</summary>
    public required string Name { get; init; }

    /// <summary>Most recently reported state.</summary>
    public required AgentStatus Status { get; init; }

    /// <summary>Local installation identity reported by the computer.</summary>
    public required string? AgentInstanceId { get; init; }

    /// <summary>Computer hostname, when available.</summary>
    public required string? Hostname { get; init; }

    /// <summary>Version reported by the service.</summary>
    public required string? Version { get; init; }

    /// <summary>Standard or legacy Windows build.</summary>
    public required BuildFlavor BuildFlavor { get; init; }

    /// <summary>Version and update policy for this computer.</summary>
    public required AgentUpdate Update { get; init; }

    /// <summary>Most recent reported activity, if known.</summary>
    public required DateTimeOffset? LastSeenAt { get; init; }
}

/// <summary>Version information and update policy for this computer.</summary>
public sealed class AgentUpdate
{
    /// <summary>Most recently reported state.</summary>
    public required UpdateStatus Status { get; init; }

    /// <summary>Version currently running on the computer.</summary>
    public required string? CurrentVersion { get; init; }

    /// <summary>Latest published version for this computer.</summary>
    public required string? LatestVersion { get; init; }

    /// <summary>Update version reported by the service.</summary>
    public string? LatestUpdateVersion { get; init; }

    /// <summary>Commit identifier of the latest build, if available.</summary>
    public string? LatestCommit { get; init; }

    /// <summary>Oldest supported version for this computer.</summary>
    public required string? MinimumSupportedVersion { get; init; }

    /// <summary>Release channel.</summary>
    public required string Channel { get; init; }

    /// <summary>Whether the computer requires an update.</summary>
    public required bool Required { get; init; }
}
