using LeaseCore.Platform.Api.Persistence;
using LeaseCore.Platform.Api.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Platform.Api.Endpoints;

/// <summary>The journal (O4): who did what, newest first.</summary>
[Tags("Journal")]
public static class JournalEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/journal")]
    [Authorize(Policy = PlatformPolicies.Read)]
    public static async Task<Ok<List<JournalEntryDto>>> List(string? tenant, string? actor, int? take, PlatformDbContext db, CancellationToken ct)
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
}
