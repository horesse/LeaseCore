using LeaseCore.Platform.Api.Domain;
using LeaseCore.Platform.Api.Persistence;
using LeaseCore.Platform.Api.Subscriptions;
using LeaseCore.Platform.Contracts;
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

        await BackfillQuotasAsync(db, cancellationToken);
        await SeedClustersAsync(db, cancellationToken);

        foreach (var section in configuration.GetSection("Platform:Seed:Tenants").GetChildren())
        {
            var id = section["Id"] ?? throw new InvalidOperationException($"{section.Path}:Id is not set.");
            if (await db.Tenants.AnyAsync(t => t.Id == id, cancellationToken))
            {
                continue;
            }

            var plan = await db.Plans.SingleAsync(p => p.Code == (section["Plan"] ?? "corporate"), cancellationToken);
            var now = clock.GetUtcNow();
            var tenant = Tenant.Existing(
                id, section["Name"] ?? id, plan, section["Database"] ?? Tenant.DatabaseOf(id), section["Bucket"], section.GetValue("Demo", false), now);
            db.Tenants.Add(tenant);
            if (tenant.Demo)
            {
                await SeedInvoicesAsync(db, tenant, plan, cancellationToken);
            }

            db.Journal.Add(JournalEntry.Write(now, "platform", id, "tenant.seeded", $"Арендатор «{section["Name"] ?? id}» добавлен в каталог готовым, тариф {plan.Name}"));
            await db.SaveChangesAsync(cancellationToken);
            Seeded(logger, id);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// The shared cluster and the clusters the platform has a connection to (<c>ConnectionStrings:cluster-&lt;id&gt;</c>) join
    /// the registry, the others as dedicated ones that take no new companies; the C2 card edits them next.
    /// </summary>
    private async Task SeedClustersAsync(PlatformDbContext db, CancellationToken ct)
    {
        const string prefix = "cluster-";
        var configured = configuration.GetSection("ConnectionStrings").GetChildren()
            .Select(c => c.Key)
            .Where(k => k.StartsWith(prefix, StringComparison.Ordinal) && !k.EndsWith("-replication", StringComparison.Ordinal)
                && !k.EndsWith("-storage", StringComparison.Ordinal) && !k.EndsWith("-search", StringComparison.Ordinal))
            .Select(k => k[prefix.Length..]);
        var known = await db.Clusters.Select(c => c.Id).ToListAsync(ct);
        foreach (var id in configured.Append(Tenant.SharedCluster).Distinct().Except(known))
        {
            db.Clusters.Add(Cluster.Configured(id, clock.GetUtcNow()));
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// The plans and companies of a catalog from before the quotas: the default limits go into the plans of the same code
    /// that have none, and every company takes its plan's name and limits.
    /// </summary>
    private static async Task BackfillQuotasAsync(PlatformDbContext db, CancellationToken ct)
    {
        var plans = await db.Plans.ToListAsync(ct);
        var defaults = FeatureCatalog.DefaultPlans().ToDictionary(p => p.Code);
        foreach (var plan in plans.Where(p => p.Quotas.Count == 0 && defaults.ContainsKey(p.Code)))
        {
            foreach (var quota in defaults[plan.Code].Quotas)
            {
                plan.SetQuota(quota.Resource, quota.Limit, quota.Kind, quota.OveragePrice);
            }
        }

        var byCode = plans.ToDictionary(p => p.Code);
        foreach (var tenant in await db.Tenants.Where(t => t.PlanName == string.Empty).ToListAsync(ct))
        {
            tenant.Recompute(byCode[tenant.PlanCode]);
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// A demo company of development gets the history of T7: a payer, three paid months and the invoice of this month,
    /// due in ten days. One on a plan with a fixed price has bought 10 GB of files on top of its plan («Квоты»).
    /// </summary>
    private async Task SeedInvoicesAsync(PlatformDbContext db, Tenant tenant, Plan plan, CancellationToken ct)
    {
        tenant.SetPayer(new Payer(tenant.Name, "591234567", "230023, г. Гродно, ул. Ожешко, 38", "BY20 0000 3012 0000 0000 0000 0000", "buh@example.by"));
        if (!plan.PriceFrom && plan.Quota(QuotaResources.Storage) is not null)
        {
            tenant.SetQuotaExtra(plan, QuotaResources.Storage, 10L << 30, 45m, null, clock.GetUtcNow(), "seed");
        }

        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var month = Billing.MonthOf(today);
        for (var back = 3; back >= 0; back--)
        {
            var period = month.AddMonths(-back);
            var lines = Billing.Lines(plan, tenant.Extras, tenant.QuotaExtras, period, period, [], null);
            var invoice = Invoice.Issue(await Invoicing.NextNumberAsync(db, period, ct), tenant.Id, period, lines, period, tenant.Payer);
            if (back > 0)
            {
                invoice.Pay(period.AddDays(1), "п/п демо", "seed");
            }

            db.Invoices.Add(invoice);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Tenant {Tenant} seeded into the catalog")]
    private static partial void Seeded(ILogger logger, string tenant);
}
