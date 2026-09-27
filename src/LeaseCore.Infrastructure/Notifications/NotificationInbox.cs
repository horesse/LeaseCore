using System.Security.Claims;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Infrastructure.Notifications;

/// <summary>CMN-4: one notification as the bell shows it.</summary>
public sealed record NotificationView(long Id, NotificationKind Kind, string Title, string Text, string Link, DateTimeOffset CreatedAt, bool Read);

/// <param name="Unread">All unread, not only the ones in <see cref="Items"/>.</param>
public sealed record NotificationsPage(IReadOnlyList<NotificationView> Items, int Unread);

/// <summary>
/// CMN-4: the caller's notifications: the unit filter of the context keeps the ones at the caller's unit and below
/// (ORG-6), then the caller's roles decide. A partner has no unit of the tree and gets none.
/// </summary>
public sealed class NotificationInbox(NotificationsDbContext db)
{
    public const int PageSize = 20;

    public async Task<NotificationsPage> ListAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        var query = Mine(user);
        var userId = UserId(user);
        var unread = await query.CountAsync(n => !db.Reads.Any(r => r.NotificationId == n.Id && r.UserId == userId), ct);
        var items = await query
            .OrderByDescending(n => n.CreatedAt)
            .ThenByDescending(n => n.Id)
            .Take(PageSize)
            .Select(n => new NotificationView(n.Id, n.Kind, n.Title, n.Text, n.Link, n.CreatedAt, db.Reads.Any(r => r.NotificationId == n.Id && r.UserId == userId)))
            .ToListAsync(ct);
        return new NotificationsPage(items, unread);
    }

    /// <summary>Marks the caller's notifications read: one, or all of them when <paramref name="id"/> is null.</summary>
    public async Task<int> MarkReadAsync(ClaimsPrincipal user, long? id, DateTimeOffset now, CancellationToken ct)
    {
        var userId = UserId(user);
        var ids = await Mine(user).Where(n => id == null || n.Id == id).Select(n => n.Id).ToListAsync(ct);
        foreach (var notification in ids)
        {
            await db.Database.ExecuteSqlAsync(
                $"insert into notifications.reads (notification_id, user_id, read_at) values ({notification}, {userId}, {now}) on conflict do nothing",
                ct);
        }

        return ids.Count;
    }

    private IQueryable<Notification> Mine(ClaimsPrincipal user)
    {
        var userId = UserId(user);
        var roles = user.FindAll("roles").Select(c => c.Value).ToList();
        return db.Notifications.AsNoTracking()
            .Where(n => n.Roles.Any(r => roles.Contains(r)) && (n.ExceptUserId == null || n.ExceptUserId != userId));
    }

    private static string UserId(ClaimsPrincipal user) =>
        user.FindFirst("sub")?.Value ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? throw new InvalidOperationException("The caller has no subject.");
}
