using System.Security.Claims;
using LeaseCore.Infrastructure.Persistence;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace LeaseCore.Infrastructure.Notifications;

public static class NotificationRegistration
{
    /// <summary>CMN-4: the notifications' schema and the inbox. <see cref="NotifyHandler"/> is added to Wolverine by the host.</summary>
    public static IHostApplicationBuilder AddNotifications(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddModuleDbContext<NotificationsDbContext>(NotificationsDbContext.SchemaName);
        builder.Services.AddScoped<NotificationInbox>();
        return builder;
    }

    /// <summary>The bell: the caller's latest notifications with the unread count, and marking them read.</summary>
    public static IEndpointRouteBuilder MapNotificationEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/notifications").WithTags("Notifications");
        group.MapGet("/", (NotificationInbox inbox, ClaimsPrincipal user, CancellationToken ct) => inbox.ListAsync(user, ct))
            .RequireAuthorization(Policies.Authenticated);
        group.MapPost("/{id:long}/read", async (long id, NotificationInbox inbox, ClaimsPrincipal user, TimeProvider clock, CancellationToken ct) =>
                await inbox.MarkReadAsync(user, id, clock.GetUtcNow(), ct) > 0 ? Results.NoContent() : Results.NotFound())
            .RequireAuthorization(Policies.Authenticated);
        group.MapPost("/read", async (NotificationInbox inbox, ClaimsPrincipal user, TimeProvider clock, CancellationToken ct) =>
            {
                await inbox.MarkReadAsync(user, null, clock.GetUtcNow(), ct);
                return Results.NoContent();
            })
            .RequireAuthorization(Policies.Authenticated);
        return app;
    }
}
