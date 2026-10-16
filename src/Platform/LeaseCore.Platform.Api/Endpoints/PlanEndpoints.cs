using System.Text.Json;
using LeaseCore.Platform.Api.Domain;
using LeaseCore.Platform.Api.Persistence;
using LeaseCore.Platform.Api.Security;
using LeaseCore.Platform.Contracts;
using LeaseCore.SharedKernel.Errors;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Wolverine;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Platform.Api.Endpoints;

/// <summary>B3: out of sale, or back on sale.</summary>
public sealed record ArchivePlanRequest(bool Archived);

/// <summary>
/// The plans (B1, B2, the constructor B3). A changed offer changes the functions of every company on the plan:
/// each gets a <see cref="TenantChanged"/>.
/// </summary>
[Tags("Plans")]
public static class PlanEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/plans")]
    [Authorize(Policy = PlatformPolicies.Read)]
    public static async Task<Ok<List<PlanDto>>> List(PlatformDbContext db, CancellationToken ct)
    {
        var plans = await db.Plans.AsNoTracking().OrderBy(p => p.Order).ToListAsync(ct);
        var counts = await db.Tenants.Where(t => t.Status != TenantStatus.Deleted).GroupBy(t => t.PlanCode)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return TypedResults.Ok(plans.Select(p => PlanDto.From(p, counts.GetValueOrDefault(p.Code))).ToList());
    }

    /// <summary>B3: a new plan of the constructor, empty or a copy of another; it goes on sale at once, last in the list.</summary>
    [WolverinePost("/api/plans")]
    [Authorize(Policy = PlatformPolicies.ManagePlans)]
    public static async Task<Created<PlanDto>> Create(
        CreatePlanRequest request, PlatformDbContext db, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        if (await db.Plans.AnyAsync(p => p.Code == request.Code, ct))
        {
            throw new ConflictException($"Тариф {request.Code} уже есть.");
        }

        var source = request.CopyOf is { Length: > 0 } copy ? await TenantEndpoints.PlanAsync(db, copy, ct) : null;
        var order = (await db.Plans.MaxAsync(p => (int?)p.Order, ct) ?? 0) + 1;
        var plan = Plan.Design(request.Code, request.Name, request.MonthlyPrice, request.PriceFrom, order, source);
        db.Plans.Add(plan);
        db.Journal.Add(JournalEntry.Write(
            clock.GetUtcNow(), http.Actor(), null, "plan.created",
            $"Тариф {plan.Name} ({plan.Code}): {plan.MonthlyPrice:0.##} BYN/мес" + (source is null ? string.Empty : $", копия «{source.Name}»")));
        return TypedResults.Created($"/api/plans/{plan.Code}", PlanDto.From(plan, 0));
    }

    /// <summary>Takes the plan out of sale or puts it back; the companies on it keep it.</summary>
    [WolverinePost("/api/plans/{code}/archive")]
    [Authorize(Policy = PlatformPolicies.ManagePlans)]
    public static async Task<Ok<PlanDto>> Archive(
        string code, ArchivePlanRequest request, PlatformDbContext db, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        var plan = await TenantEndpoints.PlanAsync(db, code, ct);
        plan.Archive(request.Archived);
        var tenants = await db.Tenants.CountAsync(t => t.PlanCode == code && t.Status != TenantStatus.Deleted, ct);
        db.Journal.Add(JournalEntry.Write(
            clock.GetUtcNow(), http.Actor(), null, "plan.archived",
            request.Archived ? $"Тариф {plan.Name} снят с продажи, на нём {tenants} арендаторов" : $"Тариф {plan.Name} снова в продаже"));
        return TypedResults.Ok(PlanDto.From(plan, tenants));
    }

    /// <summary>Deletes a plan no company has ever been on; one with companies, even closed ones, is archived instead.</summary>
    [WolverineDelete("/api/plans/{code}")]
    [Authorize(Policy = PlatformPolicies.ManagePlans)]
    public static async Task<NoContent> Delete(string code, PlatformDbContext db, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        var plan = await TenantEndpoints.PlanAsync(db, code, ct);
        if (plan.Trial)
        {
            throw new DomainException("Пробный тариф нужен каждой новой компании: его не удалить.");
        }

        if (await db.Tenants.AnyAsync(t => t.PlanCode == code, ct))
        {
            throw new DomainException($"На тарифе {plan.Name} есть или были арендаторы: снимите его с продажи.");
        }

        db.Plans.Remove(plan);
        db.Journal.Add(JournalEntry.Write(clock.GetUtcNow(), http.Actor(), null, "plan.deleted", $"Тариф {plan.Name} ({plan.Code}) удалён"));
        return TypedResults.NoContent();
    }

    [WolverinePut("/api/plans/{code}")]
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

        foreach (var quota in request.Quotas ?? [])
        {
            plan.SetQuota(quota.Resource, quota.Limit, quota.Kind, quota.OveragePrice);
        }

        if (request.GraceDays is { } graceDays)
        {
            plan.SetGraceDays(graceDays);
        }

        // A company's record carries the plan's name, functions and limits: LeaseCore gets the ones that changed.
        var tenants = await db.Tenants.Where(t => t.PlanCode == code && t.Status != TenantStatus.Deleted).ToListAsync(ct);
        var changed = new OutgoingMessages();
        foreach (var tenant in tenants)
        {
            var before = JsonSerializer.Serialize(tenant.ToRecord());
            tenant.Recompute(plan);
            if (before != JsonSerializer.Serialize(tenant.ToRecord()))
            {
                changed.Add(new TenantChanged(tenant.ToRecord()));
            }
        }

        db.Journal.Add(JournalEntry.Write(
            clock.GetUtcNow(), http.Actor(), null, "plan.changed",
            $"Тариф {plan.Name}: {plan.MonthlyPrice:0.##} BYN/мес, функции или лимиты изменились у {changed.Count} арендаторов"));
        return (TypedResults.Ok(PlanDto.From(plan, tenants.Count)), changed);
    }
}
