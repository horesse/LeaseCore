using System.Security.Claims;
using LeaseCore.Infrastructure.Notifications;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Api.Endpoints;

/// <summary>CMN-4, the bell: the caller's latest notifications with the unread count, and marking them read.</summary>
[Tags("Notifications")]
public static class NotificationEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/notifications")]
    [Authorize(Policy = Policies.Authenticated)]
    public static Task<NotificationsPage> List(NotificationInbox inbox, ClaimsPrincipal user, CancellationToken ct) =>
        inbox.ListAsync(user, ct);

    [WolverinePost("/api/notifications/{id:long}/read")]
    [Authorize(Policy = Policies.Authenticated)]
    public static async Task<IResult> MarkRead(long id, NotificationInbox inbox, ClaimsPrincipal user, TimeProvider clock, CancellationToken ct) =>
        await inbox.MarkReadAsync(user, id, clock.GetUtcNow(), ct) > 0 ? Results.NoContent() : Results.NotFound();

    [WolverinePost("/api/notifications/read")]
    [Authorize(Policy = Policies.Authenticated)]
    public static async Task<IResult> MarkAllRead(NotificationInbox inbox, ClaimsPrincipal user, TimeProvider clock, CancellationToken ct)
    {
        await inbox.MarkReadAsync(user, null, clock.GetUtcNow(), ct);
        return Results.NoContent();
    }
}
