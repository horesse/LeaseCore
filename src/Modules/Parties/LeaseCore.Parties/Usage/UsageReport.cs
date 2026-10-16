using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.Parties.Persistence;
using LeaseCore.Platform.Contracts;
using LeaseCore.SharedKernel.Scoping;
using Microsoft.EntityFrameworkCore;
using Wolverine;

namespace LeaseCore.Parties.Usage;

/// <summary>
/// The job <c>parties-usage</c>: measures what the company uses of its plan and reports it to the platform
/// (docs/platform.md, «Квоты»). Parties owns it as the module of the company itself: its staff, units and accounts.
/// </summary>
public sealed record ReportUsage;

public static class ReportUsageHandler
{
    public static async Task<OutgoingMessages> Handle(ReportUsage job, TenantUsage usage, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(usage);
        // The report is built by Infrastructure's tenancy, which owns the platform's events: the module only runs the job.
        return await usage.ReportAsync([], ct);
    }
}

/// <summary>The quota «Пользователи»: employees with an account who are not dismissed, in every unit.</summary>
[SystemHandler("A quota of the plan counts every employee of the company, past the units the caller sees.")]
internal sealed class UsersMeter(PartiesDbContext db, TimeProvider clock) : IUsageMeter
{
    public string Resource => QuotaResources.Users;

    public Task<long> MeasureAsync(UsageMonth month, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        return db.Employees.IgnoreQueryFilters().AsNoTracking().LongCountAsync(e => e.AccountSubject != null && (e.DismissedOn == null || e.DismissedOn > today), ct);
    }
}
