namespace CloudPrint;

/// <summary>Public releases, or an explanation when none are available.</summary>
public sealed class AgentReleaseCatalog
{
    /// <summary>Whether the catalog has a downloadable release.</summary>
    public required bool Available { get; init; }

    /// <summary>Release channel.</summary>
    public required string? Channel { get; init; }

    /// <summary>Downloadable versions in this catalog.</summary>
    public required IReadOnlyList<AgentRelease> Releases { get; init; }

    /// <summary>Reason the catalog has no available release, when supplied.</summary>
    public string? UnavailableReason { get; init; }
}

/// <summary>Installers for one release.</summary>
public sealed class AgentRelease
{
    /// <summary>Version reported by the service.</summary>
    public required string Version { get; init; }

    /// <summary>Release channel.</summary>
    public required string Channel { get; init; }

    /// <summary>Publication time, when available.</summary>
    public required DateTimeOffset? PublishedAt { get; init; }

    /// <summary>Packages for the supported platforms.</summary>
    public required IReadOnlyList<AgentInstaller> Installers { get; init; }
}

/// <summary>A downloadable installer with its expected length and SHA-256 digest.</summary>
public sealed class AgentInstaller
{
    /// <summary>Catalog filename to pass to DownloadAsync.</summary>
    public required string Filename { get; init; }

    /// <summary>Target operating system.</summary>
    public required InstallerPlatform Platform { get; init; }

    /// <summary>Processor architecture reported by the catalog.</summary>
    public required string Architecture { get; init; }

    /// <summary>Installer package format.</summary>
    public required string Format { get; init; }

    /// <summary>Content length in bytes.</summary>
    public required long SizeBytes { get; init; }

    /// <summary>Expected lowercase hexadecimal SHA-256 digest.</summary>
    public required string Sha256 { get; init; }

    /// <summary>Whether the installer supports launching from the browser.</summary>
    public bool? SupportsBrowserLaunch { get; init; }

    /// <summary>Whether this file is an alias for an older download name.</summary>
    public bool? CompatibilityAlias { get; init; }

    /// <summary>Download reference from the catalog. Pass Filename to DownloadAsync.</summary>
    public required string DownloadUrl { get; init; }
}
