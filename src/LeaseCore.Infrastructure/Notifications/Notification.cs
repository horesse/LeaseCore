using LeaseCore.Infrastructure.Auditing;
using LeaseCore.Infrastructure.Scoping;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Infrastructure.Notifications;

/// <summary>CMN-4: what the notification is about; the web app picks the icon by it.</summary>
public enum NotificationKind
{
    /// <summary>An application was passed for review and waits for a decision.</summary>
    ApplicationUnderReview = 1,

    /// <summary>A contract account went overdue.</summary>
    Overdue,

    /// <summary>DEAL-2–DEAL-4: a deal waits too long at its step, or its client failed the compliance check.</summary>
    DealReminder,

    /// <summary>DEAL-2, DEAL-3: the deal closed an application it waited for too long.</summary>
    DealClosed,

    /// <summary>A new client waits for the compliance check (design P8).</summary>
    ComplianceRequested,

    /// <summary>A power of attorney of a client's or partner's employee expires soon (design P5).</summary>
    PowerOfAttorneyExpiring,
}

/// <summary>
/// CMN-4: an in-app notification to everyone holding one of the unit permissions of <see cref="Roles"/> in the owner
/// unit: the people who work with the record it links to (ORG-6). <see cref="NotificationInbox"/> checks them and
/// <see cref="ExceptUserId"/>.
/// </summary>
[NotAudited("A message about audited changes, not a change itself.")]
public sealed class Notification : IUnitScoped
{
    public long Id { get; private set; }

    public NotificationKind Kind { get; private set; }

    /// <summary>Makes a repeated event (a retried message, a replayed ledger) one notification.</summary>
    public string Key { get; private set; } = null!;

    public string Title { get; private set; } = null!;

    public string Text { get; private set; } = null!;

    /// <summary>Where a click leads in the web app, e.g. <c>/applications/12</c>.</summary>
    public string Link { get; private set; } = null!;

    /// <summary>The unit permissions (<c>Permissions</c> codes) of the readers; the column keeps its old name.</summary>
    public List<string> Roles { get; private set; } = [];

    public LTree OwnerUnitPath { get; private set; }

    /// <summary>Who caused it (<c>sub</c>) and does not need to hear about it.</summary>
    public string? ExceptUserId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
}

/// <summary>CMN-4: a notification one user has read; a shared notification is read by each of its readers alone.</summary>
[NotAudited("The reader's own mark, not business data.")]
public sealed class NotificationRead
{
    public long NotificationId { get; private set; }

    public string UserId { get; private set; } = null!;

    public DateTimeOffset ReadAt { get; private set; }
}
