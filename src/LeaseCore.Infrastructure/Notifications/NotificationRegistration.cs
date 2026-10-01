using LeaseCore.Infrastructure.Persistence;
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
}
