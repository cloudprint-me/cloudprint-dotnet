using System.Text.Json.Serialization;

namespace CloudPrint;

/// <summary>The account and credential behind the current Print API token.</summary>
public sealed class AccountContext
{
    /// <summary>Account identified by the current bearer token.</summary>
    public required Guid AccountId { get; init; }

    /// <summary>Display name of the authenticated account.</summary>
    public required string AccountName { get; init; }

    /// <summary>Account API Client ID for client credentials.</summary>
    public Guid? ClientAppId { get; init; }

    /// <summary>Name of the account-owned API client.</summary>
    public string? ClientAppName { get; init; }

    /// <summary>Developer Application identifier.</summary>
    public Guid? ApplicationId { get; init; }

    /// <summary>Display name of the Developer Application.</summary>
    public string? ApplicationName { get; init; }

    /// <summary>Whether access comes from an account credential or an installation.</summary>
    public required AuthorizationMode AuthorizationMode { get; init; }

    /// <summary>Installation used to obtain Print API tokens, if applicable.</summary>
    public required Guid? InstallationId { get; init; }

    /// <summary>Scopes granted to an account-owned client.</summary>
    public IReadOnlyList<Permission>? Scopes { get; init; }

    /// <summary>Permissions approved for this installation token.</summary>
    public IReadOnlyList<Permission>? Permissions { get; init; }
}

/// <summary>A customer relationship. The installation ID authorizes printing and the relationship ID selects management operations.</summary>
public sealed class ManagedAccount
{
    /// <summary>Identifier for account administration.</summary>
    public required Guid RelationshipId { get; init; }

    /// <summary>Developer Account that manages this relationship.</summary>
    public required Guid DeveloperAccountId { get; init; }

    /// <summary>Customer account ID. Pass this as the expected account when issuing installation tokens.</summary>
    [JsonPropertyName("cloudprint_account_id")]
    public required Guid CloudPrintAccountId { get; init; }

    /// <summary>Stable identifier in the integrator’s system.</summary>
    public required string ExternalCustomerId { get; init; }

    /// <summary>Display name.</summary>
    public required string Name { get; init; }

    /// <summary>Developer Application identifier.</summary>
    public required Guid ApplicationId { get; init; }

    /// <summary>Installation used to obtain Print API tokens, if applicable.</summary>
    public required Guid? InstallationId { get; init; }

    /// <summary>Identifier for this invitation, distinct from the connected agent ID.</summary>
    public required Guid? AgentEnrollmentId { get; init; }

    /// <summary>Expiration time of the initial setup link, when available.</summary>
    public required DateTimeOffset? AgentOnboardingExpiresAt { get; init; }

    [JsonInclude, JsonRequired, JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
    internal string? AgentOnboardingUrl { get; init; }

    /// <summary>Account setup progress, independent of printer availability.</summary>
    public required OnboardingStatus OnboardingStatus { get; init; }

    /// <summary>Most recently reported state.</summary>
    public required AccountStatus Status { get; init; }

    /// <summary>Creation time on the server.</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>Last modification time of the relationship.</summary>
    public required DateTimeOffset UpdatedAt { get; init; }

    /// <summary>Current health, returned by get and list operations.</summary>
    public ManagedAccountHealth? Health { get; init; }

    /// <summary>Whether the account is active with an online computer and printer.</summary>
    public bool IsReadyToPrint => Status == AccountStatus.Active && Health is { OnlineAgentCount: > 0, OnlinePrinterCount: > 0 };

    /// <summary>Returns the opaque, secret URL including the token fragment. Never log or cache it.</summary>
    public string? GetOnboardingUrl() => AgentOnboardingUrl;
}

/// <summary>Current counts and last activity across the account.</summary>
public sealed class ManagedAccountHealth
{
    /// <summary>Total computers on this account.</summary>
    public required int AgentCount { get; init; }

    /// <summary>Computers currently online.</summary>
    public required int OnlineAgentCount { get; init; }

    /// <summary>Total printers on this account.</summary>
    public required int PrinterCount { get; init; }

    /// <summary>Printers currently online.</summary>
    public required int OnlinePrinterCount { get; init; }

    /// <summary>Most recent reported activity, if known.</summary>
    public required DateTimeOffset? LastSeenAt { get; init; }
}

/// <summary>The lifecycle of one computer invitation.</summary>
public sealed class Invitation
{
    /// <summary>Identifier for this invitation, distinct from the connected agent ID.</summary>
    public required Guid AgentEnrollmentId { get; init; }

    /// <summary>Display name.</summary>
    public required string Name { get; init; }

    /// <summary>Most recently reported state.</summary>
    public required InvitationStatus Status { get; init; }

    /// <summary>Expiration time of the invitation.</summary>
    public required DateTimeOffset ExpiresAt { get; init; }

    /// <summary>Creation time on the server.</summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>Identifier of the associated computer.</summary>
    public required Guid? AgentId { get; init; }

    /// <summary>Time the invitation was used, if claimed.</summary>
    public required DateTimeOffset? ClaimedAt { get; init; }

    /// <summary>Time access was revoked, if applicable.</summary>
    public required DateTimeOffset? RevokedAt { get; init; }
}

/// <summary>A single-use invitation. Keep the onboarding URL out of logs and caches.</summary>
public sealed class IssuedInvitation
{
    /// <summary>Identifier for this invitation, distinct from the connected agent ID.</summary>
    public required Guid AgentEnrollmentId { get; init; }

    /// <summary>Expiration time of the invitation.</summary>
    public required DateTimeOffset ExpiresAt { get; init; }

    [JsonInclude, JsonRequired, JsonIgnore(Condition = JsonIgnoreCondition.WhenWriting)]
    internal string AgentOnboardingUrl { get; init; } = string.Empty;

    /// <summary>Most recently reported state.</summary>
    public required InvitationStatus Status { get; init; }

    /// <summary>Returns the opaque, secret URL including the token fragment. Never log or cache it.</summary>
    public string GetOnboardingUrl() => AgentOnboardingUrl;
}

/// <summary>A computer connected to a managed account.</summary>
public sealed class ManagedAgent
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

    /// <summary>Most recent reported activity, if known.</summary>
    public required DateTimeOffset? LastSeenAt { get; init; }

    /// <summary>Creation time on the server.</summary>
    public required DateTimeOffset? CreatedAt { get; init; }

    /// <summary>Time access was revoked, if applicable.</summary>
    public required DateTimeOffset? RevokedAt { get; init; }
}

/// <summary>Operational counts over a monthly reporting period.</summary>
public sealed class Usage
{
    /// <summary>Reporting month in YYYY-MM format.</summary>
    public required string Period { get; init; }

    /// <summary>Start of the reporting period.</summary>
    public required DateTimeOffset StartsAt { get; init; }

    /// <summary>End of the reporting period.</summary>
    public required DateTimeOffset EndsAt { get; init; }

    /// <summary>Number of managed accounts in the reporting period.</summary>
    public required long ManagedAccounts { get; init; }

    /// <summary>Active computers during the reporting period.</summary>
    public required long ActiveAgents { get; init; }

    /// <summary>Number of jobs in the reporting period.</summary>
    public required long PrintJobs { get; init; }
}
