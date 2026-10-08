namespace LeaseCore.Platform.Api.Domain;

/// <summary>
/// One action of the platform's administrators or of the platform itself (O4 of the design): who, when, which company
/// and what. Append-only: the journal is how the platform answers «кто отключил арендатора».
/// </summary>
public sealed class JournalEntry
{
    private JournalEntry()
    {
    }

    public long Id { get; private set; }

    public DateTimeOffset At { get; private set; }

    /// <summary>The administrator's login, or <c>platform</c> for the platform's own steps.</summary>
    public string Actor { get; private set; } = null!;

    public string? TenantId { get; private set; }

    /// <summary>A short code of the action: <c>tenant.created</c>, <c>tenant.status</c>, <c>plan.changed</c>…</summary>
    public string Action { get; private set; } = null!;

    /// <summary>The action in words for the administrator.</summary>
    public string Details { get; private set; } = null!;

    public static JournalEntry Write(DateTimeOffset at, string actor, string? tenantId, string action, string details) =>
        new() { At = at, Actor = actor, TenantId = tenantId, Action = action, Details = details };
}
