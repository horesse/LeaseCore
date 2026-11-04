using System.Globalization;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Revisions;
using LeaseCore.Infrastructure.Locks;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Infrastructure.Security;
using LeaseCore.SharedKernel.Security;
using Marten;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Wolverine;
using Wolverine.Http;
using Wolverine.Marten;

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
/// CTR-3–6: supplementary agreements and the contract on a date, over the contract's stream (docs/marten.md). The draft
/// is read by staff and written by deal managers; the contract must be visible (ORG-4), otherwise 404. <c>If-Match</c>
/// carries the draft version.
/// </summary>
[Tags("Contracts")]
[MartenStore(typeof(IContractsStore))]
public static class RevisionEndpoints
{
    // CTR-5: «the contract on D» and «the contract on D as we knew it on K».
    [WolverineGet("/api/contracts/{id:long}/as-of")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<Results<Ok<ContractAsOfDto>, NotFound>> GetAsOf(
        long id, DateOnly on, DateOnly? known, IQuerySession session, UnitScope scope, TimeProvider clock, HttpContext http, CancellationToken ct)
    {
        var contract = await ContractEndpoints.LoadVisibleAsync(session, scope, id, ct);
        if (contract is null)
        {
            return TypedResults.NotFound();
        }

        var header = RevisionTimeline.InForce(contract.Revisions, on, known is { } k ? EndOfDay(k, clock) : null);
        var revision = header is null ? null : await session.LoadAsync<Revision>(header.Id, ct);
        return TypedResults.Ok(revision is null
            ? new ContractAsOfDto(on, known, null, null, null)
            : new ContractAsOfDto(
                on,
                known,
                RevisionSummaryDto.From(revision),
                SnapshotView.For(revision.Snapshot, SensitiveDataMasking.CanReadSensitive(http), ContractEndpoints.IsPartner(http)),
                revision.Schedule));
    }

    // CTR-6: 204 when the contract has no open draft.
    [WolverineGet("/api/contracts/{id:long}/draft")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<Results<Ok<DraftDto>, NoContent, NotFound>> GetDraft(
        long id, IQuerySession session, UnitScope scope, TimeProvider clock, HttpContext http, CancellationToken ct)
    {
        var contract = await ContractEndpoints.LoadVisibleAsync(session, scope, id, ct);
        if (contract is null)
        {
            return TypedResults.NotFound();
        }

        var state = await RevisionDrafting.FindAsync(session, contract, ct);
        return state is null ? TypedResults.NoContent() : TypedResults.Ok(ToDto(state, http, clock));
    }

    // CTR-6: two versions compared; version 0 is the revision the draft was made from.
    [WolverineGet("/api/contracts/{id:long}/draft/diff")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<List<FieldChange>> GetDraftDiff(
        long id, int from, int to, IQuerySession session, RevisionDrafting drafting, HttpContext http, CancellationToken ct)
    {
        var state = await drafting.RequireAsync(session, id, ct);
        DraftPayload Payload(int number) => number == 0
            ? state.BasePayload
            : state.Versions.SingleOrDefault(v => v.Number == number)?.Payload ?? throw new SharedKernel.Errors.NotFoundException($"Версии {number} у черновика нет.");
        var canRead = SensitiveDataMasking.CanReadSensitive(http);
        return RevisionDiff.Compare(Payload(from), Payload(to)).Select(c => c.For(canRead)).ToList();
    }

    [WolverinePost("/api/contracts/{id:long}/draft")]
    [Authorize(Policy = Policies.ContractRevise)]
    public static async Task<Created<DraftDto>> OpenDraft(
        long id, OpenDraftRequest request, IDocumentSession session, RevisionDrafting drafting, TimeProvider clock, HttpContext http, CancellationToken ct)
    {
        var state = await drafting.OpenAsync(session, id, request.Kind, ContractEndpoints.Author(http.User), clock.GetUtcNow(), ContractEndpoints.Today(clock), ct);
        return TypedResults.Created($"/api/contracts/{id}/draft", ToDto(state, http, clock));
    }

    [WolverinePut("/api/contracts/{id:long}/draft")]
    [Authorize(Policy = Policies.ContractRevise)]
    public static async Task<Ok<DraftDto>> SaveDraft(
        long id, DraftInput input, IDocumentSession session, RevisionDrafting drafting, EditLocks locks, TimeProvider clock, HttpContext http,
        CancellationToken ct)
    {
        await locks.EnsureNotLockedByOtherAsync(DraftLock(id), http.User.FindFirst("sub")?.Value, clock.GetUtcNow(), ct);
        var state = await drafting.SaveAsync(
            session, id, input, ContractEndpoints.ExpectedVersion(http.Request), ContractEndpoints.Author(http.User), clock.GetUtcNow(),
            ContractEndpoints.Today(clock), ct);
        return TypedResults.Ok(ToDto(state, http, clock));
    }

    [WolverinePost("/api/contracts/{id:long}/draft/rollback")]
    [Authorize(Policy = Policies.ContractRevise)]
    public static async Task<Ok<DraftDto>> RollbackDraft(
        long id, RollbackDraftRequest request, IDocumentSession session, RevisionDrafting drafting, EditLocks locks, TimeProvider clock, HttpContext http,
        CancellationToken ct)
    {
        await locks.EnsureNotLockedByOtherAsync(DraftLock(id), http.User.FindFirst("sub")?.Value, clock.GetUtcNow(), ct);
        var state = await drafting.RollbackAsync(
            session, id, request.Version, ContractEndpoints.ExpectedVersion(http.Request), ContractEndpoints.Author(http.User), clock.GetUtcNow(), ct);
        return TypedResults.Ok(ToDto(state, http, clock));
    }

    // The revision, the register and Billing are one transaction: the messages leave the outbox with the events.
    [WolverinePost("/api/contracts/{id:long}/draft/sign")]
    [Authorize(Policy = Policies.ContractRevise)]
    public static async Task<(Ok<ContractDto>, OutgoingMessages)> SignDraft(
        long id, IDocumentSession session, RevisionDrafting drafting, EditLocks locks, TimeProvider clock, HttpContext http, CancellationToken ct)
    {
        await locks.EnsureNotLockedByOtherAsync(DraftLock(id), http.User.FindFirst("sub")?.Value, clock.GetUtcNow(), ct);
        var (contract, messages) = await drafting.SignAsync(
            session, id, ContractEndpoints.ExpectedVersion(http.Request), ContractEndpoints.Author(http.User), clock.GetUtcNow(), ContractEndpoints.Today(clock), ct);
        var outgoing = new OutgoingMessages();
        outgoing.AddRange(messages);
        return (TypedResults.Ok(await ContractEndpoints.ToDtoAsync(session, contract, http.Response, ct)), outgoing);
    }

    [WolverineDelete("/api/contracts/{id:long}/draft")]
    [Authorize(Policy = Policies.ContractRevise)]
    public static async Task<NoContent> DiscardDraft(
        long id, IDocumentSession session, RevisionDrafting drafting, TimeProvider clock, HttpContext http, CancellationToken ct)
    {
        await drafting.DiscardAsync(session, id, ContractEndpoints.Author(http.User), clock.GetUtcNow(), ct);
        return TypedResults.NoContent();
    }

    // CTR-8: who is editing the draft; the lock lives five minutes and the form extends it while open.
    [WolverineGet("/api/contracts/{id:long}/draft/lock")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<Results<Ok<EditLockState>, NoContent>> GetDraftLock(
        long id, EditLocks locks, TimeProvider clock, HttpContext http, CancellationToken ct) =>
        await locks.GetAsync(DraftLock(id), http.User.FindFirst("sub")?.Value, clock.GetUtcNow(), ct) is { } state
            ? TypedResults.Ok(state)
            : TypedResults.NoContent();

    [WolverinePost("/api/contracts/{id:long}/draft/lock")]
    [Authorize(Policy = Policies.ContractRevise)]
    public static async Task<EditLockState> TakeDraftLock(
        long id, bool? force, IQuerySession session, RevisionDrafting drafting, EditLocks locks, TimeProvider clock, HttpContext http, CancellationToken ct)
    {
        await drafting.RequireAsync(session, id, ct);
        var author = ContractEndpoints.Author(http.User);
        return await locks.AcquireAsync(DraftLock(id), author.Subject ?? "?", author.Name ?? "?", clock.GetUtcNow(), force == true, ct);
    }

    [WolverineDelete("/api/contracts/{id:long}/draft/lock")]
    [Authorize(Policy = Policies.ContractRevise)]
    public static async Task<NoContent> ReleaseDraftLock(long id, EditLocks locks, HttpContext http, CancellationToken ct)
    {
        await locks.ReleaseAsync(DraftLock(id), http.User.FindFirst("sub")?.Value ?? "?", ct);
        return TypedResults.NoContent();
    }

    private static string DraftLock(long contractId) => $"draft:{contractId.ToString(CultureInfo.InvariantCulture)}";

    private static DraftDto ToDto(DraftState state, HttpContext http, TimeProvider clock)
    {
        var draft = state.Draft;
        var latest = state.Latest.Payload;
        var canRead = SensitiveDataMasking.CanReadSensitive(http);
        http.Response.Headers.ETag = $"\"{draft.LastVersion.ToString(CultureInfo.InvariantCulture)}\"";
        return new DraftDto(
            draft.DraftId,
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
