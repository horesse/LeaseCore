using LeaseCore.Parties.Contracts;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Persistence;
using LeaseCore.SharedKernel.Masking;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Wolverine.EntityFrameworkCore;

namespace LeaseCore.Parties.Endpoints;

/// <param name="Status">The current status: the latest decision, or «не проверен» without one. ORG-9: sensitive.</param>
/// <param name="Decisions">Every decision, newest first. ORG-10: staff only, never a partner.</param>
public sealed record ComplianceDto([property: Sensitive] ComplianceStatus Status, IReadOnlyList<ComplianceDecisionDto> Decisions);

/// <param name="Status">ORG-9: sensitive, as is the reason.</param>
public sealed record ComplianceDecisionDto(
    long Id, [property: Sensitive] ComplianceStatus Status, [property: Sensitive(MaskMode.Full)] string? Comment, DateTimeOffset DecidedAt, string? DecidedByName);

/// <param name="Comment">Required unless the client is approved.</param>
public sealed record DecideComplianceRequest(ComplianceStatus Status, string? Comment);

/// <summary>
/// PER-6: the client's compliance status with the history of decisions. A compliance officer decides; the status is
/// the client's, not an application's, and contracts keep it as a field of their own (CTR-7), updated by the
/// <see cref="ClientComplianceChanged"/> event from the outbox.
/// </summary>
internal static class ComplianceEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/parties/{id:long}/compliance").WithTags("Parties");

        group.MapGet("/", async Task<Results<Ok<ComplianceDto>, NotFound>> (long id, PartiesDbContext db, CancellationToken ct) =>
            {
                var party = await db.Parties.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, ct);
                return party is null ? TypedResults.NotFound() : TypedResults.Ok(await ToDtoAsync(db, party, ct));
            })
            .RequireAuthorization(Policies.Staff);

        // The decision, the party's status and the event are one transaction: the event leaves the outbox only if both are saved.
        group.MapPost("/", async Task<Results<Ok<ComplianceDto>, NotFound>> (
                long id, DecideComplianceRequest request, IDbContextOutbox<PartiesDbContext> outbox, HttpContext http, TimeProvider clock,
                ILogger<Party> logger, CancellationToken ct) =>
            {
                var db = outbox.DbContext;
                var party = await db.Parties.SingleOrDefaultAsync(p => p.Id == id, ct);
                if (party is null)
                {
                    return TypedResults.NotFound();
                }

                var decision = party.DecideCompliance(
                    request.Status,
                    request.Comment,
                    http.User.FindFirst("sub")?.Value,
                    http.User.FindFirst("name")?.Value ?? http.User.Identity?.Name,
                    clock.GetUtcNow());
                db.ComplianceDecisions.Add(decision);
                await outbox.PublishAsync(new ClientComplianceChanged(party.Id, (ClientComplianceStatus)decision.Status, decision.DecidedAt));
                await outbox.SaveChangesAndFlushMessagesAsync(ct);
                PartiesLog.ComplianceDecided(logger, party.Id, decision.Status.ToString());
                return TypedResults.Ok(await ToDtoAsync(db, party, ct));
            })
            .RequireAuthorization(Policies.Compliance);
    }

    private static async Task<ComplianceDto> ToDtoAsync(PartiesDbContext db, Party party, CancellationToken ct)
    {
        var decisions = await db.ComplianceDecisions.AsNoTracking()
            .Where(d => d.PartyId == party.Id)
            .OrderByDescending(d => d.DecidedAt).ThenByDescending(d => d.Id)
            .Select(d => new ComplianceDecisionDto(d.Id, d.Status, d.Comment, d.DecidedAt, d.DecidedByName))
            .ToListAsync(ct);
        return new ComplianceDto(party.Compliance, decisions);
    }
}
