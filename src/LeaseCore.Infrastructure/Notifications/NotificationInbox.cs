using System.Linq.Expressions;
using System.Security.Claims;
using LeaseCore.Infrastructure.Authorization;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.SharedKernel.Security;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Infrastructure.Notifications;

/// <summary>CMN-4: one notification as the bell shows it.</summary>
public sealed record NotificationView(long Id, NotificationKind Kind, string Title, string Text, string Link, DateTimeOffset CreatedAt, bool Read);

/// <param name="Unread">All unread, not only the ones in <see cref="Items"/>.</param>
public sealed record NotificationsPage(IReadOnlyList<NotificationView> Items, int Unread);

/// <summary>
/// CMN-4: the caller's notifications: those of a permission the caller holds in the notification's unit (ORG-6). A
/// partner has no unit of the tree and gets none.
/// </summary>
public sealed class NotificationInbox(NotificationsDbContext db, UnitScope scope)
{
    /// <summary>What the notifications written before the role constructor named by a realm role mean now.</summary>
    private static readonly IReadOnlyDictionary<string, string[]> Legacy = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        [Permissions.ApplicationWrite] = ["deal-manager"],
        [Permissions.PartyCheck] = ["compliance-officer"],
        [Permissions.PaymentAllocate] = ["accountant"],
    };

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
        var notification = Expression.Parameter(typeof(Notification), "n");
        var names = Expression.Property(notification, nameof(Notification.Roles));
        var owner = Expression.Property(notification, nameof(Notification.OwnerUnitPath));
        Expression mine = Expression.Constant(false);
        foreach (var permission in AccessModel.UnitPermissions)
        {
            var units = scope.UnitsOf(permission);
            if (units.IsEmpty)
            {
                continue;
            }

            // (roles && [names]) && (roots @> owner || owner = any(exact)), with the arrays as parameters.
            string[] accepted = [permission, .. Legacy.GetValueOrDefault(permission) ?? []];
            LTree[] roots = [.. units.Roots.Select(r => new LTree(r))];
            LTree[] exact = [.. units.Exact.Select(e => new LTree(e.Path))];
            var name = Expression.Parameter(typeof(string), "r");
            var root = Expression.Parameter(typeof(LTree), "p");
            var named = Expression.Call(typeof(Enumerable), nameof(Enumerable.Any), [typeof(string)], names,
                Expression.Lambda<Func<string, bool>>(Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [typeof(string)], Constant(accepted), name), name));
            var within = Expression.OrElse(
                Expression.Call(typeof(Enumerable), nameof(Enumerable.Any), [typeof(LTree)], Constant(roots),
                    Expression.Lambda<Func<LTree, bool>>(Expression.Call(root, typeof(LTree).GetMethod(nameof(LTree.IsAncestorOf), [typeof(LTree)])!, owner), root)),
                Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [typeof(LTree)], Constant(exact), owner));
            mine = Expression.OrElse(mine, Expression.AndAlso(named, within));
        }

        return db.Notifications.AsNoTracking()
            .Where(Expression.Lambda<Func<Notification, bool>>(mine, notification))
            .Where(n => n.ExceptUserId == null || n.ExceptUserId != userId);
    }

    /// <summary>A value EF sends as a parameter, not inlined into the SQL.</summary>
    private static MemberExpression Constant<T>(T value) => Expression.Property(Expression.Constant(new Box<T>(value)), nameof(Box<T>.Value));

    private sealed record Box<T>(T Value);

    private static string UserId(ClaimsPrincipal user) =>
        user.FindFirst("sub")?.Value ?? user.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? throw new InvalidOperationException("The caller has no subject.");
}
