using LeaseCore.Platform.Api.Domain;
using LeaseCore.Platform.Api.Persistence;
using LeaseCore.Platform.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Platform.Api.Endpoints;

/// <summary>The paid functions (F1): what each plan offers and how many companies have each.</summary>
[Tags("Features")]
public static class FeatureEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/features")]
    [Authorize(Policy = PlatformPolicies.Read)]
    public static async Task<Ok<List<FeatureDto>>> List(PlatformDbContext db, CancellationToken ct)
    {
        var plans = await db.Plans.AsNoTracking().OrderBy(p => p.Order).ToListAsync(ct);
        var tenants = await db.Tenants.AsNoTracking().Where(t => t.Status != TenantStatus.Deleted).Select(t => t.Features).ToListAsync(ct);
        return TypedResults.Ok(FeatureCatalog.All.Select(f => new FeatureDto(
            f.Code, f.Name, f.Description,
            plans.ToDictionary(p => p.Code, p => p.Offer(f.Code).Availability),
            tenants.Count(features => features.Contains(f.Code)))).ToList());
    }
}
