using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Scoping;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace LeaseCore.Infrastructure.Notifications;

/// <summary>
/// CMN-4: in-app notifications, schema <c>notifications</c>. Shared by the modules like the audit journal: a module
/// sends <see cref="Notify"/> through its outbox, in the transaction of the change, and <see cref="NotifyHandler"/>
/// writes it here.
/// </summary>
public sealed class NotificationsDbContext(DbContextOptions<NotificationsDbContext> options, UnitScope unitScope)
    : ModuleDbContext(options, unitScope, SchemaName)
{
    public const string SchemaName = "notifications";

    public DbSet<Notification> Notifications => Set<Notification>();

    public DbSet<NotificationRead> Reads => Set<NotificationRead>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("ltree");

        modelBuilder.Entity<Notification>(b =>
        {
            b.ToTable("notifications");
            b.Property(n => n.Id).UseIdentityByDefaultColumn();
            b.Property(n => n.Kind).HasConversion<string>().HasMaxLength(40);
            b.Property(n => n.Key).HasMaxLength(200);
            b.Property(n => n.Title).HasMaxLength(300);
            b.Property(n => n.Text).HasMaxLength(1000);
            b.Property(n => n.Link).HasMaxLength(300);
            b.Property(n => n.ExceptUserId).HasMaxLength(100);
            b.HasIndex(n => n.Key).IsUnique();
            b.HasIndex(n => n.OwnerUnitPath).HasMethod("gist");
            b.HasIndex(n => n.CreatedAt);
        });

        modelBuilder.Entity<NotificationRead>(b =>
        {
            b.ToTable("reads");
            b.HasKey(r => new { r.NotificationId, r.UserId });
            b.Property(r => r.UserId).HasMaxLength(100);
        });
    }
}

/// <summary>Lets <c>dotnet ef migrations add</c> build the model without the web host.</summary>
internal sealed class NotificationsDesignTimeFactory : IDesignTimeDbContextFactory<NotificationsDbContext>
{
    public NotificationsDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<NotificationsDbContext>();
        ModuleDbContextRegistration.Configure(options, "Host=localhost;Database=leasecore", NotificationsDbContext.SchemaName);
        return new NotificationsDbContext(options.Options, new UnitScope());
    }
}
