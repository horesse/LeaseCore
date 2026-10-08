using LeaseCore.Platform.Api.Domain;
using LeaseCore.Platform.Api.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Platform.Api.Seeding;

/// <summary>
/// Migrates the catalog at start and seeds what a fresh platform needs: the plans (once, then the B2 editor owns them)
/// and the companies that work already (<c>Platform:Seed:Tenants:N:Id</c>, <c>:Name</c>, <c>:Database</c>, <c>:Bucket</c>,
/// <c>:Plan</c>, <c>:Demo</c>; the demo companies of development), which are not prepared again.
/// </summary>
internal sealed partial class PlatformDatabase(IServiceScopeFactory scopes, IConfiguration configuration, TimeProvider clock, ILogger<PlatformDatabase> logger)
    : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        await db.Database.MigrateAsync(cancellationToken);

        if (!await db.Plans.AnyAsync(cancellationToken))
        {
            db.Plans.AddRange(FeatureCatalog.DefaultPlans());
            await db.SaveChangesAsync(cancellationToken);
        }

        foreach (var section in configuration.GetSection("Platform:Seed:Tenants").GetChildren())
        {
            var id = section["Id"] ?? throw new InvalidOperationException($"{section.Path}:Id is not set.");
            if (await db.Tenants.AnyAsync(t => t.Id == id, cancellationToken))
            {
                continue;
            }

            var plan = await db.Plans.SingleAsync(p => p.Code == (section["Plan"] ?? "corporate"), cancellationToken);
            var now = clock.GetUtcNow();
            db.Tenants.Add(Tenant.Existing(
                id, section["Name"] ?? id, plan, section["Database"] ?? Tenant.DatabaseOf(id), section["Bucket"], section.GetValue("Demo", false), now));
            db.Journal.Add(JournalEntry.Write(now, "platform", id, "tenant.seeded", $"Арендатор «{section["Name"] ?? id}» добавлен в каталог готовым, тариф {plan.Name}"));
            await db.SaveChangesAsync(cancellationToken);
            Seeded(logger, id);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Information, Message = "Tenant {Tenant} seeded into the catalog")]
    private static partial void Seeded(ILogger logger, string tenant);
}
