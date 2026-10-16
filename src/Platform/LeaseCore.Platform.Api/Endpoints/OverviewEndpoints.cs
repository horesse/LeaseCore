using LeaseCore.Platform.Api.Domain;
using LeaseCore.Platform.Api.Persistence;
using LeaseCore.Platform.Api.Provisioning;
using LeaseCore.Platform.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Platform.Api.Endpoints;

/// <summary>The overview (T1).</summary>
[Tags("Overview")]
public static class OverviewEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/overview")]
    [Authorize(Policy = PlatformPolicies.Read)]
    public static async Task<Ok<OverviewDto>> Get(PlatformDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var today = SubscriptionEndpoints.Today(clock);
        var unpaid = await db.Invoices.AsNoTracking().Where(i => i.Status == InvoiceStatus.Issued).Select(i => new { i.Total, i.DueOn }).ToListAsync(ct);
        var tenants = await db.Tenants.AsNoTracking().Where(t => t.Status != TenantStatus.Deleted).ToListAsync(ct);
        var plans = await db.Plans.AsNoTracking().OrderBy(p => p.Order).ToListAsync(ct);
        var byCode = plans.ToDictionary(p => p.Code);
        var provisioning = await db.Provisionings.AsNoTracking().Where(p => p.Step != ProvisioningStep.Done).ToDictionaryAsync(p => p.Id, ct);
        var recent = await db.Journal.AsNoTracking().OrderByDescending(j => j.At).ThenByDescending(j => j.Id).Take(10).ToListAsync(ct);

        // What needs a look: a company being prepared (a failed step first), in grace, suspended.
        var attention = tenants
            .Where(t => t.Status is TenantStatus.Provisioning or TenantStatus.Grace or TenantStatus.Suspended)
            .OrderByDescending(t => provisioning.GetValueOrDefault(t.Id)?.Error is not null)
            .ThenBy(t => t.StatusSince)
            .Select(t => TenantRowDto.From(t, byCode[t.PlanCode], provisioning.GetValueOrDefault(t.Id)))
            .ToList();
        return TypedResults.Ok(new OverviewDto(
            tenants.Count,
            Enum.GetValues<TenantStatus>().Where(s => s != TenantStatus.Deleted).ToDictionary(s => s, s => tenants.Count(t => t.Status == s)),
            [.. plans.Select(p => new PlanCountDto(p.Code, p.Name, tenants.Count(t => t.PlanCode == p.Code)))],
            tenants.Sum(t => t.MonthlyAmount(byCode[t.PlanCode])),
            attention,
            [.. recent.Select(JournalEntryDto.From)],
            unpaid.Sum(i => i.Total),
            unpaid.Count(i => i.DueOn < today),
            unpaid.Where(i => i.DueOn < today).Sum(i => i.Total)));
    }
}
