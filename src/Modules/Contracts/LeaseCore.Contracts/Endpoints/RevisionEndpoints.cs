using System.Globalization;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Persistence;
using LeaseCore.Contracts.Revisions;
using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Security;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Contracts.Endpoints;

/// <param name="Revision">The revision in force; <c>null</c> when none applied on <paramref name="On"/> (or none was known).</param>
public sealed record ContractAsOfDto(DateOnly On, DateOnly? KnownOn, RevisionSummaryDto? Revision, RevisionSnapshot? Snapshot, PaymentSchedule? Schedule);

/// <param name="RestoredFrom">CTR-6: a rollback to that version.</param>
public sealed record DraftVersionDto(int Number, DateTimeOffset CreatedAt, string? CreatedByName, int? RestoredFrom);

/// <param name="Editable">CTR-3: the groups of fields the kind may change; dates and ground always.</param>
/// <param name="Version">The latest version: the optimistic lock, also the <c>ETag</c>; send it back as <c>If-Match</c>.</param>
/// <param name="Base">The revision the draft was made from.</param>
/// <param name="Changes">CTR-6: the latest version against <paramref name="Base"/>.</param>
/// <param name="Problems">Why the latest version cannot be signed today; empty when it can.</param>
public sealed record DraftDto(
    long Id,
    int Number,
    RevisionKind Kind,
    string KindName,
    IReadOnlyList<FieldGroup> Editable,
    int Version,
    DateTimeOffset CreatedAt,
    string? CreatedByName,
    RevisionSummaryDto Base,
    DateOnly SignedOn,
    DateOnly EffectiveFrom,
    string? Basis,
    RevisionSnapshot Snapshot,
    PaymentSchedule Schedule,
    IReadOnlyList<FieldChange> Changes,
    IReadOnlyList<DraftVersionDto> Versions,
    IReadOnlyList<string> Problems);

public sealed record OpenDraftRequest(RevisionKind Kind);

public sealed record RollbackDraftRequest(int Version);

/// <summary>
/// CTR-3–6: supplementary agreements and the contract on a date. The draft is read by staff and written by deal
/// managers; the contract must be visible (ORG-4), otherwise 404. <c>If-Match</c> carries the draft version.
/// </summary>
internal static class RevisionEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/contracts/{id:long}").WithTags("Contracts");

        // CTR-5: «the contract on D» and «the contract on D as we knew it on K».
        group.MapGet("/as-of", async Task<Results<Ok<ContractAsOfDto>, NotFound>> (
                long id, DateOnly on, DateOnly? known, ContractsDbContext db, TimeProvider clock, HttpContext http, CancellationToken ct) =>
            {
                if (!await db.Contracts.AnyAsync(c => c.Id == id, ct))
                {
                    return TypedResults.NotFound();
                }

                var revisions = await db.Revisions.AsNoTracking().Where(r => r.ContractId == id).ToListAsync(ct);
                var revision = RevisionTimeline.InForce(revisions, on, known is { } k ? EndOfDay(k, clock) : null);
                return TypedResults.Ok(revision is null
                    ? new ContractAsOfDto(on, known, null, null, null)
                    : new ContractAsOfDto(
                        on,
                        known,
                        RevisionSummaryDto.From(revision),
                        SnapshotView.For(revision.Snapshot, SensitiveDataMasking.CanReadSensitive(http), http.User.IsInRole(Roles.Partner)),
                        revision.Schedule));
            })
            .RequireAuthorization(Policies.Workspace);

        // CTR-6: 204 when the contract has no open draft.
        group.MapGet("/draft", async Task<Results<Ok<DraftDto>, NoContent, NotFound>> (
                long id, RevisionDrafting drafting, ContractsDbContext db, TimeProvider clock, HttpContext http, CancellationToken ct) =>
            {
                if (!await db.Contracts.AnyAsync(c => c.Id == id, ct))
                {
                    return TypedResults.NotFound();
                }

                var state = await drafting.FindAsync(id, ct);
                return state is null ? TypedResults.NoContent() : TypedResults.Ok(ToDto(state, http, clock));
            })
            .RequireAuthorization(Policies.Staff);

        // CTR-6: two versions compared; version 0 is the revision the draft was made from.
        group.MapGet("/draft/diff", async (long id, int from, int to, RevisionDrafting drafting, HttpContext http, CancellationToken ct) =>
            {
                var state = await drafting.RequireAsync(id, ct);
                DraftPayload Payload(int number) => number == 0
                    ? state.BasePayload
                    : state.Versions.SingleOrDefault(v => v.Number == number)?.Payload ?? throw new SharedKernel.Errors.NotFoundException($"Версии {number} у черновика нет.");
                var canRead = SensitiveDataMasking.CanReadSensitive(http);
                return RevisionDiff.Compare(Payload(from), Payload(to)).Select(c => c.For(canRead)).ToList();
            })
            .RequireAuthorization(Policies.Staff);

        group.MapPost("/draft", async (long id, OpenDraftRequest request, RevisionDrafting drafting, TimeProvider clock, HttpContext http, CancellationToken ct) =>
            {
                var state = await drafting.OpenAsync(id, request.Kind, ContractEndpoints.Author(http.User), clock.GetUtcNow(), ContractEndpoints.Today(clock), ct);
                return TypedResults.Created($"/api/contracts/{id}/draft", ToDto(state, http, clock));
            })
            .RequireAuthorization(Policies.DealManager);

        group.MapPut("/draft", async (
                long id, DraftInput input, RevisionDrafting drafting, ContractsDbContext db, TimeProvider clock, HttpContext http, CancellationToken ct) =>
            {
                await EditLocks.EnsureNotLockedByOtherAsync(db, DraftLock(id), http.User.FindFirst("sub")?.Value, clock.GetUtcNow(), ct);
                var state = await drafting.SaveAsync(
                    id, input, ContractEndpoints.ExpectedVersion(http.Request), ContractEndpoints.Author(http.User), clock.GetUtcNow(), ContractEndpoints.Today(clock), ct);
                return TypedResults.Ok(ToDto(state, http, clock));
            })
            .RequireAuthorization(Policies.DealManager);

        group.MapPost("/draft/rollback", async (
                long id, RollbackDraftRequest request, RevisionDrafting drafting, ContractsDbContext db, TimeProvider clock, HttpContext http, CancellationToken ct) =>
            {
                await EditLocks.EnsureNotLockedByOtherAsync(db, DraftLock(id), http.User.FindFirst("sub")?.Value, clock.GetUtcNow(), ct);
                var state = await drafting.RollbackAsync(
                    id, request.Version, ContractEndpoints.ExpectedVersion(http.Request), ContractEndpoints.Author(http.User), clock.GetUtcNow(), ct);
                return TypedResults.Ok(ToDto(state, http, clock));
            })
            .RequireAuthorization(Policies.DealManager);

        group.MapPost("/draft/sign", async (long id, RevisionDrafting drafting, ContractsDbContext db, TimeProvider clock, HttpContext http, CancellationToken ct) =>
            {
                await EditLocks.EnsureNotLockedByOtherAsync(db, DraftLock(id), http.User.FindFirst("sub")?.Value, clock.GetUtcNow(), ct);
                var contract = await drafting.SignAsync(
                    id, ContractEndpoints.ExpectedVersion(http.Request), ContractEndpoints.Author(http.User), clock.GetUtcNow(), ContractEndpoints.Today(clock), ct);
                return TypedResults.Ok(await ContractEndpoints.ToDtoAsync(db, contract, http.Response, ct));
            })
            .RequireAuthorization(Policies.DealManager);

        group.MapDelete("/draft", async (long id, RevisionDrafting drafting, TimeProvider clock, CancellationToken ct) =>
            {
                await drafting.DiscardAsync(id, clock.GetUtcNow(), ct);
                return TypedResults.NoContent();
            })
            .RequireAuthorization(Policies.DealManager);

        // CTR-8: who is editing the draft; the lock lives five minutes and the form extends it while open.
        group.MapGet("/draft/lock", async Task<Results<Ok<EditLockState>, NoContent>> (long id, ContractsDbContext db, TimeProvider clock, HttpContext http, CancellationToken ct) =>
                await EditLocks.GetAsync(db, DraftLock(id), http.User.FindFirst("sub")?.Value, clock.GetUtcNow(), ct) is { } state
                    ? TypedResults.Ok(state)
                    : TypedResults.NoContent())
            .RequireAuthorization(Policies.Staff);

        group.MapPost("/draft/lock", async (long id, bool? force, RevisionDrafting drafting, ContractsDbContext db, TimeProvider clock, HttpContext http, CancellationToken ct) =>
            {
                await drafting.RequireAsync(id, ct);
                var author = ContractEndpoints.Author(http.User);
                return await EditLocks.AcquireAsync(db, DraftLock(id), author.Subject ?? "?", author.Name ?? "?", clock.GetUtcNow(), force == true, ct);
            })
            .RequireAuthorization(Policies.DealManager);

        group.MapDelete("/draft/lock", async (long id, ContractsDbContext db, HttpContext http, CancellationToken ct) =>
            {
                await EditLocks.ReleaseAsync(db, DraftLock(id), http.User.FindFirst("sub")?.Value ?? "?", ct);
                return TypedResults.NoContent();
            })
            .RequireAuthorization(Policies.DealManager);
    }

    private static string DraftLock(long contractId) => $"draft:{contractId.ToString(CultureInfo.InvariantCulture)}";

    private static DraftDto ToDto(DraftState state, HttpContext http, TimeProvider clock)
    {
        var draft = state.Draft;
        var latest = state.Latest.Payload;
        var canRead = SensitiveDataMasking.CanReadSensitive(http);
        http.Response.Headers.ETag = $"\"{draft.LastVersion.ToString(CultureInfo.InvariantCulture)}\"";
        return new DraftDto(
            draft.Id,
            draft.Number,
            draft.Kind,
            RevisionKinds.Name(draft.Kind),
            [.. RevisionKinds.Editable(draft.Kind).Order()],
            draft.LastVersion,
            draft.CreatedAt,
            draft.CreatedByName,
            RevisionSummaryDto.From(state.Base),
            latest.SignedOn,
            latest.EffectiveFrom,
            latest.Basis,
            SnapshotView.For(latest.Snapshot, canRead, isPartner: false),
            latest.Schedule,
            RevisionDiff.Compare(state.BasePayload, latest).Select(c => c.For(canRead)).ToList(),
            state.Versions.OrderByDescending(v => v.Number).Select(v => new DraftVersionDto(v.Number, v.CreatedAt, v.CreatedByName, v.RestoredFrom)).ToList(),
            RevisionDrafting.Problems(state, ContractEndpoints.Today(clock)));
    }

    /// <summary>CTR-5: «as we knew on K» takes what was recorded before the end of day K, local time.</summary>
    private static DateTimeOffset EndOfDay(DateOnly day, TimeProvider clock)
    {
        var midnight = day.AddDays(1).ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(midnight, clock.LocalTimeZone.GetUtcOffset(midnight));
    }
}
