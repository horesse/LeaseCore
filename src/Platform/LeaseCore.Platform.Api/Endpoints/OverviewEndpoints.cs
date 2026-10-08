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

/// <summary>The overview (T1), the journal (O4) and the signed-in administrator.</summary>
[Tags("Overview")]
public static class OverviewEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/overview", OperationId = "GetOverview")]
    [Authorize(Policy = PlatformPolicies.Read)]
    public static async Task<Ok<OverviewDto>> Overview(PlatformDbContext db, CancellationToken ct)
    {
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
            [.. recent.Select(JournalEntryDto.From)]));
    }

    [NonTransactional]
    [WolverineGet("/api/journal", OperationId = "ListJournal")]
    [Authorize(Policy = PlatformPolicies.Read)]
    public static async Task<Ok<List<JournalEntryDto>>> Journal(string? tenant, string? actor, int? take, PlatformDbContext db, CancellationToken ct)
    {
        var entries = db.Journal.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(tenant))
        {
            entries = entries.Where(j => j.TenantId == tenant);
        }

        if (!string.IsNullOrWhiteSpace(actor))
        {
            entries = entries.Where(j => j.Actor == actor);
        }

        var rows = await entries.OrderByDescending(j => j.At).ThenByDescending(j => j.Id).Take(Math.Clamp(take ?? 100, 1, 500)).ToListAsync(ct);
        return TypedResults.Ok(rows.Select(JournalEntryDto.From).ToList());
    }

    [NonTransactional]
    [WolverineGet("/api/me", OperationId = "GetPlatformUser")]
    [Authorize(Policy = PlatformPolicies.Read)]
    public static Ok<PlatformUserDto> Me(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        var user = http.User;
        var name = string.Join(' ', new[] { user.FindFirst("family_name")?.Value, user.FindFirst("given_name")?.Value }.Where(n => !string.IsNullOrWhiteSpace(n)));
        return TypedResults.Ok(new PlatformUserDto(
            user.FindFirst("sub")?.Value,
            user.Identity?.Name,
            name.Length == 0 ? null : name,
            user.FindFirst("email")?.Value,
            [.. user.FindAll("roles").Select(c => c.Value).Where(PlatformRoles.All.Contains).Order(StringComparer.Ordinal)]));
    }
}
