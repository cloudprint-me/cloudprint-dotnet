using System.Text.Json.Serialization;

namespace CloudPrint;

/// <summary>Permission values supported by CloudPrint.</summary>
public enum Permission
{
    /// <summary><c>agents:read</c></summary>
    [JsonStringEnumMemberName("agents:read")]
    AgentsRead,
    /// <summary><c>printers:read</c></summary>
    [JsonStringEnumMemberName("printers:read")]
    PrintersRead,
    /// <summary><c>documents:write</c></summary>
    [JsonStringEnumMemberName("documents:write")]
    DocumentsWrite,
    /// <summary><c>print_jobs:write</c></summary>
    [JsonStringEnumMemberName("print_jobs:write")]
    PrintJobsWrite,
    /// <summary><c>print_jobs:read</c></summary>
    [JsonStringEnumMemberName("print_jobs:read")]
    PrintJobsRead,
}

/// <summary>Document format values supported by CloudPrint.</summary>
public enum DocumentFormat
{
    /// <summary><c>pdf</c></summary>
    Pdf,
    /// <summary><c>raw</c></summary>
    Raw,
}

/// <summary>Raw language values supported by CloudPrint.</summary>
public enum RawLanguage
{
    /// <summary><c>tspl</c></summary>
    Tspl,
    /// <summary><c>zpl</c></summary>
    Zpl,
    /// <summary><c>cpcl</c></summary>
    Cpcl,
    /// <summary><c>escpos</c></summary>
    Escpos,
}

/// <summary>Print job status values supported by CloudPrint.</summary>
public enum PrintJobStatus
{
    /// <summary><c>pending</c></summary>
    Pending,
    /// <summary><c>reserved</c></summary>
    Reserved,
    /// <summary><c>printing</c></summary>
    Printing,
    /// <summary><c>printed</c></summary>
    Printed,
    /// <summary><c>failed</c></summary>
    Failed,
    /// <summary><c>cancelled</c></summary>
    Cancelled,
}

/// <summary>Print intent values supported by CloudPrint.</summary>
public enum PrintIntent
{
    /// <summary><c>document</c></summary>
    Document,
    /// <summary><c>shipping_label</c></summary>
    ShippingLabel,
    /// <summary><c>product_label</c></summary>
    ProductLabel,
    /// <summary><c>invoice</c></summary>
    Invoice,
    /// <summary><c>packing_slip</c></summary>
    PackingSlip,
    /// <summary><c>a4_document</c></summary>
    [JsonStringEnumMemberName("a4_document")]
    A4Document,
    /// <summary><c>receipt</c></summary>
    Receipt,
}

/// <summary>Color mode values supported by CloudPrint.</summary>
public enum ColorMode
{
    /// <summary><c>default</c></summary>
    Default,
    /// <summary><c>monochrome</c></summary>
    Monochrome,
    /// <summary><c>color</c></summary>
    Color,
}

/// <summary>Duplex mode values supported by CloudPrint.</summary>
public enum DuplexMode
{
    /// <summary><c>default</c></summary>
    Default,
    /// <summary><c>simplex</c></summary>
    Simplex,
    /// <summary><c>duplex_long_edge</c></summary>
    DuplexLongEdge,
    /// <summary><c>duplex_short_edge</c></summary>
    DuplexShortEdge,
}

/// <summary>Scale mode values supported by CloudPrint.</summary>
public enum ScaleMode
{
    /// <summary><c>none</c></summary>
    None,
    /// <summary><c>fit</c></summary>
    Fit,
}

/// <summary>Orientation values supported by CloudPrint.</summary>
public enum Orientation
{
    /// <summary><c>default</c></summary>
    Default,
    /// <summary><c>portrait</c></summary>
    Portrait,
    /// <summary><c>landscape</c></summary>
    Landscape,
}

/// <summary>Printer status values supported by CloudPrint.</summary>
public enum PrinterStatus
{
    /// <summary><c>online</c></summary>
    Online,
    /// <summary><c>offline</c></summary>
    Offline,
    /// <summary><c>unknown</c></summary>
    Unknown,
}

/// <summary>Agent status values supported by CloudPrint.</summary>
public enum AgentStatus
{
    /// <summary><c>online</c></summary>
    Online,
    /// <summary><c>offline</c></summary>
    Offline,
    /// <summary><c>revoked</c></summary>
    Revoked,
}

/// <summary>Printer backend values supported by CloudPrint.</summary>
public enum PrinterBackend
{
    /// <summary><c>cups</c></summary>
    Cups,
    /// <summary><c>windows_native</c></summary>
    WindowsNative,
    /// <summary><c>simulate</c></summary>
    Simulate,
}

/// <summary>Configuration issue values supported by CloudPrint.</summary>
public enum ConfigurationIssue
{
    /// <summary><c>interactive_output_port</c></summary>
    InteractiveOutputPort,
}

/// <summary>Status source values supported by CloudPrint.</summary>
public enum StatusSource
{
    /// <summary><c>unknown</c></summary>
    Unknown,
    /// <summary><c>configured</c></summary>
    Configured,
    /// <summary><c>cups_ipp</c></summary>
    CupsIpp,
    /// <summary><c>windows_spooler</c></summary>
    WindowsSpooler,
}

/// <summary>Status reason values supported by CloudPrint.</summary>
public enum StatusReason
{
    /// <summary><c>configured_offline</c></summary>
    ConfiguredOffline,
    /// <summary><c>door_open</c></summary>
    DoorOpen,
    /// <summary><c>error</c></summary>
    Error,
    /// <summary><c>no_toner</c></summary>
    NoToner,
    /// <summary><c>not_accepting_jobs</c></summary>
    NotAcceptingJobs,
    /// <summary><c>offline</c></summary>
    Offline,
    /// <summary><c>out_of_memory</c></summary>
    OutOfMemory,
    /// <summary><c>output_bin_full</c></summary>
    OutputBinFull,
    /// <summary><c>page_punt</c></summary>
    PagePunt,
    /// <summary><c>paper_jam</c></summary>
    PaperJam,
    /// <summary><c>paper_out</c></summary>
    PaperOut,
    /// <summary><c>paper_problem</c></summary>
    PaperProblem,
    /// <summary><c>paused</c></summary>
    Paused,
    /// <summary><c>pending_deletion</c></summary>
    PendingDeletion,
    /// <summary><c>server_unknown</c></summary>
    ServerUnknown,
    /// <summary><c>stopped</c></summary>
    Stopped,
    /// <summary><c>unavailable</c></summary>
    Unavailable,
    /// <summary><c>user_intervention</c></summary>
    UserIntervention,
    /// <summary><c>work_offline</c></summary>
    WorkOffline,
}

/// <summary>Build flavor values supported by CloudPrint.</summary>
public enum BuildFlavor
{
    /// <summary><c>standard</c></summary>
    Standard,
    /// <summary><c>windows7-legacy</c></summary>
    [JsonStringEnumMemberName("windows7-legacy")]
    Windows7Legacy,
}

/// <summary>Update status values supported by CloudPrint.</summary>
public enum UpdateStatus
{
    /// <summary><c>up_to_date</c></summary>
    UpToDate,
    /// <summary><c>available</c></summary>
    Available,
    /// <summary><c>required</c></summary>
    Required,
    /// <summary><c>unknown</c></summary>
    Unknown,
}

/// <summary>Authorization mode values supported by CloudPrint.</summary>
public enum AuthorizationMode
{
    /// <summary><c>client_credentials</c></summary>
    ClientCredentials,
    /// <summary><c>app_installation</c></summary>
    AppInstallation,
}

/// <summary>Onboarding status values supported by CloudPrint.</summary>
public enum OnboardingStatus
{
    /// <summary><c>provisioning</c></summary>
    Provisioning,
    /// <summary><c>waiting_for_agent</c></summary>
    WaitingForAgent,
    /// <summary><c>ready</c></summary>
    Ready,
    /// <summary><c>failed</c></summary>
    Failed,
}

/// <summary>Account status values supported by CloudPrint.</summary>
public enum AccountStatus
{
    /// <summary><c>provisioning</c></summary>
    Provisioning,
    /// <summary><c>active</c></summary>
    Active,
    /// <summary><c>suspended</c></summary>
    Suspended,
    /// <summary><c>closed</c></summary>
    Closed,
}

/// <summary>Invitation status values supported by CloudPrint.</summary>
public enum InvitationStatus
{
    /// <summary><c>pending</c></summary>
    Pending,
    /// <summary><c>claimed</c></summary>
    Claimed,
    /// <summary><c>expired</c></summary>
    Expired,
    /// <summary><c>revoked</c></summary>
    Revoked,
}

/// <summary>Installer platform values supported by CloudPrint.</summary>
public enum InstallerPlatform
{
    /// <summary><c>macos</c></summary>
    [JsonStringEnumMemberName("macos")]
    MacOS,
    /// <summary><c>windows</c></summary>
    Windows,
    /// <summary><c>windows7</c></summary>
    Windows7,
    /// <summary><c>linux</c></summary>
    Linux,
}
