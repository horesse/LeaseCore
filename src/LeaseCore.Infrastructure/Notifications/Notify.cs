using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Infrastructure.Notifications;

/// <summary>
/// CMN-4: a notification to send. A module publishes it through its outbox with the change it reports, so a rolled back
/// change notifies nobody. <paramref name="Key"/> makes a repeated message one notification.
/// </summary>
/// <param name="Roles">Who hears about it: holders of any of these unit permissions (<c>Permissions</c> codes) in the unit.</param>
/// <param name="UnitPath">The unit of the record, the same path that scopes the record (ORG-6).</param>
/// <param name="ExceptUserId">Who caused it (<c>sub</c>).</param>
public sealed record Notify(
    NotificationKind Kind, string Key, string Title, string Text, string Link, IReadOnlyList<string> Roles, string UnitPath, string? ExceptUserId,
    DateTimeOffset At);

/// <summary>CMN-4: writes a <see cref="Notify"/>; a key already written is skipped, so a retried message changes nothing.</summary>
public static class NotifyHandler
{
    public static async Task HandleAsync(Notify message, NotificationsDbContext db, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(db);
        var roles = message.Roles.ToArray();
        await db.Database.ExecuteSqlAsync(
            $"""
             insert into notifications.notifications (kind, key, title, text, link, roles, owner_unit_path, except_user_id, created_at)
             values ({message.Kind.ToString()}, {message.Key}, {message.Title}, {message.Text}, {message.Link}, {roles}, {message.UnitPath}::ltree, {message.ExceptUserId}, {message.At})
             on conflict (key) do nothing
             """,
            ct);
    }
}
