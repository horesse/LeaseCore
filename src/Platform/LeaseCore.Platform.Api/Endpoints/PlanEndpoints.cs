using LeaseCore.Platform.Api.Domain;
using LeaseCore.Platform.Api.Persistence;
using LeaseCore.Platform.Api.Security;
using LeaseCore.Platform.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Wolverine;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Platform.Api.Endpoints;

/// <summary>
/// The plans (B1, B2) and the paid functions (F1). A changed offer changes the functions of every company on the plan:
/// each gets a <see cref="TenantChanged"/>.
/// </summary>
[Tags("Plans")]
public static class PlanEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/plans", OperationId = "ListPlans")]
    [Authorize(Policy = PlatformPolicies.Read)]
    public static async Task<Ok<List<PlanDto>>> List(PlatformDbContext db, CancellationToken ct)
    {
        var plans = await db.Plans.AsNoTracking().OrderBy(p => p.Order).ToListAsync(ct);
        var counts = await db.Tenants.Where(t => t.Status != TenantStatus.Deleted).GroupBy(t => t.PlanCode)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return TypedResults.Ok(plans.Select(p => PlanDto.From(p, counts.GetValueOrDefault(p.Code))).ToList());
    }

    [WolverinePut("/api/plans/{code}", OperationId = "UpdatePlan")]
    [Authorize(Policy = PlatformPolicies.ManagePlans)]
    public static async Task<(Ok<PlanDto>, OutgoingMessages)> Update(
        string code, UpdatePlanRequest request, PlatformDbContext db, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        var plan = await TenantEndpoints.PlanAsync(db, code, ct);
        plan.Rename(request.Name, request.MonthlyPrice, request.PriceFrom);
        foreach (var offer in request.Features)
        {
            plan.SetOffer(offer.Feature, offer.Availability, offer.AddOnPrice);
        }

        var tenants = await db.Tenants.Where(t => t.PlanCode == code && t.Status != TenantStatus.Deleted).ToListAsync(ct);
        var changed = new OutgoingMessages();
        foreach (var tenant in tenants)
        {
            var before = tenant.Features;
            tenant.Recompute(plan);
            if (!before.SequenceEqual(tenant.Features))
            {
                changed.Add(new TenantChanged(tenant.ToRecord()));
            }
        }

        db.Journal.Add(JournalEntry.Write(
            clock.GetUtcNow(), http.Actor(), null, "plan.changed",
            $"Тариф {plan.Name}: {plan.MonthlyPrice:0.##} BYN/мес, функции изменились у {changed.Count} арендаторов"));
        return (TypedResults.Ok(PlanDto.From(plan, tenants.Count)), changed);
    }

    [NonTransactional]
    [WolverineGet("/api/features", OperationId = "ListFeatures")]
    [Authorize(Policy = PlatformPolicies.Read)]
    public static async Task<Ok<List<FeatureDto>>> Features(PlatformDbContext db, CancellationToken ct)
    {
        var plans = await db.Plans.AsNoTracking().OrderBy(p => p.Order).ToListAsync(ct);
        var tenants = await db.Tenants.AsNoTracking().Where(t => t.Status != TenantStatus.Deleted).Select(t => t.Features).ToListAsync(ct);
        return TypedResults.Ok(FeatureCatalog.All.Select(f => new FeatureDto(
            f.Code, f.Name, f.Description,
            plans.ToDictionary(p => p.Code, p => p.Offer(f.Code).Availability),
            tenants.Count(features => features.Contains(f.Code)))).ToList());
    }
}
