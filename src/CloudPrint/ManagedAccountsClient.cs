namespace CloudPrint;

/// <summary>Manage accounts, invitations and agents with a fresh application assertion per call.</summary>
public sealed class ManagedAccountsClient
{
    private readonly Api _api;
    internal ManagedAccountsClient(Api api) => _api = api;

    /// <summary>Create an account and its first invitation. Persist the key and exact input before sending.</summary>
    public Task<ManagedAccount> CreateAsync(string externalCustomerId, string name, Onboarding onboarding,
        string idempotencyKey, IEnumerable<Permission>? permissions = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(onboarding);
        var body = new
        {
            externalCustomerId = Guard.Text(externalCustomerId, 160),
            name = Guard.Text(name, 120),
            agentOnboarding = onboarding.Payload,
            permissions = Permissions.Snapshot(permissions)
        };
        return _api.ReadAsync<ManagedAccount>(
            Call.Post(Routes.CreatePartnerManagedAccount, body, Guard.Key(idempotencyKey, 200)), cancellationToken,
            account => account.ExternalCustomerId == externalCustomerId.Trim(' '));
    }

    /// <summary>Get one customer account including current health.</summary>
    public Task<ManagedAccount> GetAsync(Guid relationshipId, CancellationToken cancellationToken = default) =>
        _api.ReadAsync<ManagedAccount>(new(HttpMethod.Get, Routes.GetPartnerManagedAccount(relationshipId)), cancellationToken,
            account => account.RelationshipId == relationshipId && account.Health != null);

    /// <summary>List one page, or look up an exact external customer ID without a cursor.</summary>
    public Task<Page<ManagedAccount>> ListAsync(int limit = 50, string? cursor = null, string? externalCustomerId = null,
        CancellationToken cancellationToken = default) =>
        Accounts(limit, externalCustomerId).ReadAsync(cursor, cancellationToken);

    private PageQuery<ManagedAccount> Accounts(int limit, string? externalCustomerId)
    {
        string Path(string? cursor)
        {
            if (cursor != null && (externalCustomerId != null || !Guid.TryParseExact(cursor, "D", out _)))
                throw new ArgumentException("Use a relationship UUID cursor only for unfiltered lists.", nameof(cursor));
            var query = Guard.Page(limit, cursor);
            if (externalCustomerId != null)
                query += "&external_customer_id=" + Uri.EscapeDataString(Guard.Text(externalCustomerId, 160));
            return Routes.ListPartnerManagedAccounts + query;
        }

        return new(_api, "data", Path,
            page => page.Items.All(account => account.Health != null) && (externalCustomerId == null
                ? page.NextCursor == null || Guid.TryParseExact(page.NextCursor, "D", out _)
                : page.NextCursor == null && page.Items.Count <= 1 &&
                  page.Items.All(account => account.ExternalCustomerId == externalCustomerId.Trim(' '))));
    }

    /// <summary>Enumerate managed accounts or look up a single external customer ID.</summary>
    public IAsyncEnumerable<ManagedAccount> EnumerateAsync(int pageSize = 50, string? externalCustomerId = null,
        CancellationToken cancellationToken = default) =>
        Accounts(pageSize, externalCustomerId).EnumerateAsync(cancellationToken);

    /// <summary>Suspend access for a customer.</summary>
    public Task<ManagedAccount> SuspendAsync(Guid relationshipId, CancellationToken cancellationToken = default) =>
        ChangeAsync(relationshipId, "suspend", cancellationToken);

    /// <summary>Resume access after suspension.</summary>
    public Task<ManagedAccount> ResumeAsync(Guid relationshipId, CancellationToken cancellationToken = default) =>
        ChangeAsync(relationshipId, "resume", cancellationToken);

    /// <summary>Permanently close the relationship.</summary>
    public Task<ManagedAccount> CloseAsync(Guid relationshipId, CancellationToken cancellationToken = default) =>
        ChangeAsync(relationshipId, "close", cancellationToken);

    /// <summary>Invite another computer or replace a pending invitation. Use a fresh key and state per invitation.</summary>
    public Task<IssuedInvitation> CreateInvitationAsync(Guid relationshipId, Onboarding onboarding, string idempotencyKey,
        string? name = null, Guid? replacesEnrollmentId = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(onboarding);
        if (name != null)
            Guard.Text(name, 255);
        if (replacesEnrollmentId.HasValue)
            Guard.Id(replacesEnrollmentId.Value);
        var body = new { agentOnboarding = onboarding.Payload, name, replacesEnrollmentId };
        return _api.ReadAsync<IssuedInvitation>(
            Call.Post(Routes.CreatePartnerAgentEnrollment(relationshipId), body, Guard.Key(idempotencyKey, 200)),
            cancellationToken, invitation => invitation.Status == InvitationStatus.Pending);
    }

    /// <summary>Check which agent claimed this exact invitation.</summary>
    public Task<Invitation> GetInvitationAsync(Guid relationshipId, Guid enrollmentId,
        CancellationToken cancellationToken = default) =>
        _api.ReadAsync<Invitation>(new(HttpMethod.Get, Routes.GetPartnerAgentEnrollment(relationshipId, enrollmentId)),
            cancellationToken, invitation => invitation.AgentEnrollmentId == enrollmentId);

    /// <summary>List one page of invitations, including unused and expired links.</summary>
    public Task<Page<Invitation>> ListInvitationsAsync(Guid relationshipId, int limit = 50, string? cursor = null,
        CancellationToken cancellationToken = default) =>
        Invitations(relationshipId, limit).ReadAsync(cursor, cancellationToken);

    private PageQuery<Invitation> Invitations(Guid relationshipId, int limit) =>
        new(_api, "data", cursor => Routes.ListPartnerAgentEnrollments(relationshipId) + Guard.Page(limit, cursor));

    /// <summary>Enumerate all invitations for one managed account.</summary>
    public IAsyncEnumerable<Invitation> EnumerateInvitationsAsync(Guid relationshipId, int pageSize = 50,
        CancellationToken cancellationToken = default) =>
        Invitations(relationshipId, pageSize).EnumerateAsync(cancellationToken);

    /// <summary>Revoke an unclaimed invitation.</summary>
    public Task RevokeInvitationAsync(Guid relationshipId, Guid enrollmentId, CancellationToken cancellationToken = default) =>
        _api.DeleteAsync(Routes.RevokePartnerAgentEnrollment(relationshipId, enrollmentId), cancellationToken);

    /// <summary>List computers connected to a managed account.</summary>
    public Task<Page<ManagedAgent>> ListAgentsAsync(Guid relationshipId, int limit = 50, string? cursor = null,
        CancellationToken cancellationToken = default) =>
        Agents(relationshipId, limit).ReadAsync(cursor, cancellationToken);

    private PageQuery<ManagedAgent> Agents(Guid relationshipId, int limit) =>
        new(_api, "data", cursor => Routes.ListPartnerManagedAgents(relationshipId) + Guard.Page(limit, cursor));

    /// <summary>Enumerate all connected computers for one managed account.</summary>
    public IAsyncEnumerable<ManagedAgent> EnumerateAgentsAsync(Guid relationshipId, int pageSize = 50,
        CancellationToken cancellationToken = default) =>
        Agents(relationshipId, pageSize).EnumerateAsync(cancellationToken);

    /// <summary>Revoke a connected computer's access.</summary>
    public Task RevokeAgentAsync(Guid relationshipId, Guid agentId, CancellationToken cancellationToken = default) =>
        _api.DeleteAsync(Routes.RevokePartnerManagedAgent(relationshipId, agentId), cancellationToken);

    private Task<ManagedAccount> ChangeAsync(Guid relationshipId, string action, CancellationToken ct) =>
        _api.ReadAsync<ManagedAccount>(new(HttpMethod.Post, Routes.ChangePartnerManagedAccountState(relationshipId, action)), ct,
            account => account.RelationshipId == relationshipId);
}
