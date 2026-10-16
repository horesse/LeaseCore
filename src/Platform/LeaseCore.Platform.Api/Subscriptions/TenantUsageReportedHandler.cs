using System.Globalization;
using LeaseCore.Platform.Api.Domain;
using LeaseCore.Platform.Api.Persistence;
using LeaseCore.Platform.Contracts;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Platform.Api.Subscriptions;

/// <summary>
/// Keeps LeaseCore's measurement as the company's usage of the month and writes a line of the journal when a quota
/// reaches 80%, 95% or its limit (T3, «Последние действия»). A company the catalog does not know (the configuration's
/// companies of development) is ignored.
/// </summary>
public static class TenantUsageReportedHandler
{
    public static async Task Handle(TenantUsageReported report, PlatformDbContext db, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(db);
        var tenant = await db.Tenants.AsNoTracking().SingleOrDefaultAsync(t => t.Id == report.TenantId, ct);
        if (tenant is null || !DateOnly.TryParseExact($"{report.Month}-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month))
        {
            return;
        }

        var usage = await db.Usage.SingleOrDefaultAsync(u => u.TenantId == tenant.Id && u.Month == month, ct);
        if (usage is null)
        {
            usage = TenantUsage.Of(tenant.Id, month);
            db.Usage.Add(usage);
        }

        var before = new Dictionary<string, long>(usage.Values, StringComparer.Ordinal);
        if (!usage.Measured(report.MeasuredAt, report.Usage))
        {
            return;
        }

        foreach (var quota in tenant.Quotas)
        {
            if (report.Usage.TryGetValue(quota.Resource, out var now)
                && Billing.Crossed(before.TryGetValue(quota.Resource, out var was) ? was : null, now, quota.Limit) is { } level)
            {
                db.Journal.Add(JournalEntry.Write(
                    report.MeasuredAt, "billing", tenant.Id, "quota.warning",
                    $"Квота «{QuotaNames.Name(quota.Resource)}» {(level >= 100 ? "исчерпана" : $"заполнена на {level}%")}: {QuotaFormat.Value(quota.Resource, now)} из {QuotaFormat.Value(quota.Resource, quota.Limit)}"));
            }
        }
    }
}

/// <summary>A quota's value in words: gigabytes for storage and the database, a count for the rest.</summary>
public static class QuotaFormat
{
    private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");

    public static string Value(string resource, long value) => resource is QuotaResources.Storage or QuotaResources.Database
        ? string.Create(Russian, $"{(decimal)value / FeatureCatalog.Gigabyte:0.#} ГБ")
        : value.ToString("N0", Russian);
}
