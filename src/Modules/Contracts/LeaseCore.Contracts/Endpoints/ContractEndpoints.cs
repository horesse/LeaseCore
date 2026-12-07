using System.Globalization;
using System.Security.Claims;
using LeaseCore.Contracts.Conclusion;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Domain.Events;
using LeaseCore.Contracts.Payments;
using LeaseCore.Contracts.Revisions;
using LeaseCore.Infrastructure.Auditing;
using LeaseCore.Infrastructure.Authorization;
using LeaseCore.Infrastructure.EventSourcing;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Infrastructure.Security;
using LeaseCore.Infrastructure.Web;
using LeaseCore.SharedKernel.Security;
using Marten;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wolverine;
using Wolverine.Http;
using Wolverine.Marten;

namespace LeaseCore.Contracts.Endpoints;

/// <summary>
/// CTR-1, CTR-2, CTR-7 over the contract's stream (docs/marten.md). Visibility (ORG-4) is the document's audience: an
/// invisible contract is a 404, and so are its revisions. Revisions are read-only here: a signed revision never changes;
/// supplementary agreements are made in <see cref="RevisionEndpoints"/>. A change appends its event and returns the
/// integration events to cascade; Wolverine commits both in one transaction.
/// </summary>
[Tags("Contracts")]
[MartenStore(typeof(IContractsStore))]
public static class ContractEndpoints
{
    [WolverineGet("/api/contracts")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<PagedResult<ContractListItem>> List(
        IQuerySession session, UnitScope scope, string? number, string? client, long? productId, long? applicationId, ContractStatus? status,
        DateOnly? signedFrom, DateOnly? signedTo, int? page, int? pageSize, CancellationToken ct)
    {
        var size = Math.Clamp(pageSize ?? 50, 1, 200);
        var current = Math.Max(page ?? 1, 1);
        var query = session.Query<Contract>().VisibleTo(scope);
        if (!string.IsNullOrWhiteSpace(number))
        {
            var text = number.Trim();
            query = query.Where(c => c.Number.Contains(text, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(client))
        {
            var text = client.Trim();
            query = query.Where(c => c.ClientName.Contains(text, StringComparison.OrdinalIgnoreCase));
        }

        if (productId is not null)
        {
            query = query.Where(c => c.ProductId == productId);
        }

        if (applicationId is not null)
        {
            query = query.Where(c => c.ApplicationId == applicationId);
        }

        if (status is not null)
        {
            query = query.Where(c => c.Status == status);
        }

        if (signedFrom is not null)
        {
            query = query.Where(c => c.SignedOn >= signedFrom);
        }

        if (signedTo is not null)
        {
            query = query.Where(c => c.SignedOn <= signedTo);
        }

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(c => c.Id)
            .Skip((current - 1) * size)
            .Take(size)
            .ToListAsync(ct);
        return new PagedResult<ContractListItem>(
            items.Select(c => new ContractListItem(
                c.Id, c.Number, c.SignedOn, c.Status, c.Compliance, c.ProductId, c.ProductName, c.ClientId, c.ClientName, c.ApplicationId,
                c.ApplicationNumber, c.Currency, c.Cost, c.Financed, c.OwnerUnitId)).ToList(),
            total,
            current,
            size);
    }

    [WolverineGet("/api/contracts/{id:long}")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<Results<Ok<ContractDto>, NotFound>> Get(
        long id, IQuerySession session, UnitScope scope, HttpResponse response, CancellationToken ct)
    {
        var contract = await LoadVisibleAsync(session, scope, id, ct);
        return contract is null ? TypedResults.NotFound() : TypedResults.Ok(await ToDtoAsync(session, contract, response, ct));
    }

    // PRD-8: «Как оплатить»: the methods of the contract's unit (ORG-16) with what its product changes.
    [WolverineGet("/api/contracts/{id:long}/payment-methods")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<Results<Ok<ContractPaymentMethods>, NotFound>> GetPaymentMethods(
        long id, IQuerySession session, UnitScope scope, ContractPaymentResolver resolver, CancellationToken ct)
    {
        var contract = await LoadVisibleAsync(session, scope, id, ct);
        return contract is null ? TypedResults.NotFound() : TypedResults.Ok(await resolver.ResolveAsync(contract, ct));
    }

    // CMN-3: the «История» tab: every event of the contract's stream, from the audit journal.
    [WolverineGet("/api/contracts/{id:long}/audit")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<Results<Ok<IReadOnlyList<AuditEntryDto>>, NotFound>> GetAudit(
        long id, IQuerySession session, UnitScope scope, AuditLog audit, CancellationToken ct)
    {
        if (await LoadVisibleAsync(session, scope, id, ct) is null)
        {
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(await audit.ForRootAsync(AuditRoot, id, ct));
    }

    // E4: what the parties, dictionaries and product say today about what the revision copied.
    [WolverineGet("/api/contracts/{id:long}/changes")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<Results<Ok<IReadOnlyList<ContractChange>>, NotFound>> GetChanges(
        long id, IQuerySession session, UnitScope scope, ContractChanges changes, TimeProvider clock, CancellationToken ct)
    {
        var contract = await LoadVisibleAsync(session, scope, id, ct);
        if (contract is null)
        {
            return TypedResults.NotFound();
        }

        var today = Today(clock);
        var revision = await session.LoadAsync<Revision>(RevisionTimeline.Current(contract.Revisions, today).Id, ct);
        return TypedResults.Ok(await changes.FindAsync(contract, revision!, today, ct));
    }

    // CTR-1, CTR-2: what the conclusion dialog shows: the number pattern and what stops the conclusion.
    [WolverineGet("/api/contracts/conclusion-preview")]
    [Authorize(Policy = Policies.ContractPrepare)]
    public static async Task<ConclusionPreview> PreviewConclusion(
        long applicationId, DateOnly? signedOn, ContractConclusion conclusion, TimeProvider clock, CancellationToken ct)
    {
        var today = Today(clock);
        return await conclusion.PreviewAsync(applicationId, signedOn ?? today, today, ct);
    }

    // CTR-1: the contract, its first revision and the messages to the application, the deal and Billing commit together.
    [WolverinePost("/api/contracts")]
    [Authorize(Policy = Policies.ContractConclude)]
    public static async Task<(Created<ContractDto>, OutgoingMessages)> Conclude(
        ConcludeContractRequest request, IDocumentSession session, ContractConclusion conclusion, TimeProvider clock, ClaimsPrincipal user,
        HttpResponse response, CancellationToken ct)
    {
        var today = Today(clock);
        var (contracts, _, messages) = await conclusion.ConcludeAsync(session, request.ApplicationId, null, request.SignedOn ?? today, today, Author(user), clock.GetUtcNow(), ct);
        var contract = contracts.Single();
        var outgoing = new OutgoingMessages();
        outgoing.AddRange(messages);
        return (TypedResults.Created($"/api/contracts/{contract.Id}", await ToDtoAsync(session, contract, response, ct)), outgoing);
    }

    [WolverinePost("/api/contracts/conclusion-batch-preview")]
    [Authorize(Policy = Policies.ContractConclude)]
    public static Task<ContractBatchPreview> PreviewBatch(
        ConcludeContractBatchRequest request, IDocumentSession session, ContractConclusion conclusion, TimeProvider clock, CancellationToken ct)
    {
        var today = Today(clock);
        return conclusion.PreviewBatchAsync(session, request.ApplicationId, request.Groups ?? [], request.SignedOn ?? today, today, ct);
    }

    [WolverinePost("/api/contracts/conclusion-batch")]
    [Authorize(Policy = Policies.ContractConclude)]
    public static async Task<(Created<ContractBatchResult>, OutgoingMessages)> ConcludeBatch(
        ConcludeContractBatchRequest request, IDocumentSession session, ContractConclusion conclusion, TimeProvider clock,
        ClaimsPrincipal user, CancellationToken ct)
    {
        var today = Today(clock);
        var (_, references, messages) = await conclusion.ConcludeAsync(session, request.ApplicationId, request.Groups ?? [],
            request.SignedOn ?? today, today, Author(user), clock.GetUtcNow(), ct);
        var outgoing = new OutgoingMessages();
        outgoing.AddRange(messages);
        return (TypedResults.Created($"/api/applications/{request.ApplicationId}", new ContractBatchResult(references)), outgoing);
    }

    [WolverinePost("/api/contracts/{id:long}/activate")]
    [OptionalBody<ContractActionRequest>]
    [Authorize(Policy = Policies.ContractConclude)]
    public static Task<(Results<Ok<ContractDto>, NotFound>, OutgoingMessages)> Activate(
        long id, HttpRequest http, IDocumentSession session, UnitScope scope, TimeProvider clock, ILogger<Contract> logger, CancellationToken ct) =>
        ChangeStatusAsync(id, http, session, scope, clock, logger, (contract, request, actor, now, today) =>
            contract.Activate(request.Date ?? today, request.Comment, actor, now, today), ct);

    [WolverinePost("/api/contracts/{id:long}/complete")]
    [OptionalBody<ContractActionRequest>]
    [Authorize(Policy = Policies.ContractTerminate)]
    public static Task<(Results<Ok<ContractDto>, NotFound>, OutgoingMessages)> Complete(
        long id, HttpRequest http, IDocumentSession session, UnitScope scope, TimeProvider clock, ILogger<Contract> logger, CancellationToken ct) =>
        ChangeStatusAsync(id, http, session, scope, clock, logger, (contract, request, actor, now, today) =>
            contract.Complete(request.Date ?? today, request.Comment, actor, now, today), ct);

    [WolverinePost("/api/contracts/{id:long}/buyout")]
    [OptionalBody<ContractActionRequest>]
    [Authorize(Policy = Policies.ContractTerminate)]
    public static Task<(Results<Ok<ContractDto>, NotFound>, OutgoingMessages)> BuyOut(
        long id, HttpRequest http, IDocumentSession session, UnitScope scope, TimeProvider clock, ILogger<Contract> logger, CancellationToken ct) =>
        ChangeStatusAsync(id, http, session, scope, clock, logger, (contract, request, actor, now, today) =>
            contract.BuyOut(request.Date ?? today, request.Comment, actor, now, today), ct);

    [WolverinePost("/api/contracts/{id:long}/terminate")]
    [OptionalBody<ContractActionRequest>]
    [Authorize(Policy = Policies.ContractTerminate)]
    public static Task<(Results<Ok<ContractDto>, NotFound>, OutgoingMessages)> Terminate(
        long id, HttpRequest http, IDocumentSession session, UnitScope scope, TimeProvider clock, ILogger<Contract> logger, CancellationToken ct) =>
        ChangeStatusAsync(id, http, session, scope, clock, logger, (contract, request, actor, now, today) =>
            contract.Terminate(request.Date ?? today, request.Comment, actor, now, today), ct);

    /// <summary>The contract when the caller sees it (ORG-4, ORG-8), else <c>null</c>.</summary>
    internal static async Task<Contract?> LoadVisibleAsync(IQuerySession session, UnitScope scope, long id, CancellationToken ct)
    {
        var contract = await session.LoadAsync<Contract>(ModuleEventStore.StreamKey(id), ct);
        return contract is not null && scope.Sees(contract) ? contract : null;
    }

    /// <summary>CTR-7: a lifecycle step with its business date (the body is optional); <c>If-Match</c> is checked when sent.</summary>
    private static async Task<(Results<Ok<ContractDto>, NotFound>, OutgoingMessages)> ChangeStatusAsync(
        long id, HttpRequest http, IDocumentSession session, UnitScope scope, TimeProvider clock, ILogger<Contract> logger,
        Func<Contract, ContractActionRequest, Actor, DateTimeOffset, DateOnly, StatusMoved> change, CancellationToken ct)
    {
        var stream = await session.Events.FetchForWriting<Contract>(ModuleEventStore.StreamKey(id), ct);
        if (stream.Aggregate is not { } contract || !scope.Sees(contract))
        {
            return (TypedResults.NotFound(), []);
        }

        scope.EnsureWritable(contract.OwnerUnitPath);

        if (ExpectedVersion(http) is { } expected)
        {
            contract.EnsureVersion(expected);
        }

        var request = await OptionalBody.ReadAsync<ContractActionRequest>(http, ct);
        var moved = change(contract, request ?? new ContractActionRequest(null, null), Author(http.HttpContext.User), clock.GetUtcNow(), Today(clock));
        stream.AppendOne(moved);
        var next = contract.After(moved);
        ContractsLog.StatusChanged(logger, next.Number, next.Id, contract.Status.ToString(), next.Status.ToString());

        // SRC-1: the register follows the status; Informing writes to the client about it.
        return (TypedResults.Ok(await ToDtoAsync(session, next, http.HttpContext.Response, ct)),
            [new ContractChanged(next.Id), new ContractStatusChanged(next.Id, next.Status.ToString(), moved.On)]);
    }

    internal static async Task<ContractDto> ToDtoAsync(IQuerySession session, Contract contract, HttpResponse response, CancellationToken ct)
    {
        response.Headers.ETag = $"\"{contract.DocumentVersion.ToString(CultureInfo.InvariantCulture)}\"";
        var http = response.HttpContext;
        var today = Today(http.RequestServices.GetRequiredService<TimeProvider>());
        var current = RevisionTimeline.Current(contract.Revisions, today);
        var revision = Pending(session, contract.Id, current.Id)
            ?? await session.LoadAsync<Revision>(current.Id, ct)
            ?? throw new InvalidOperationException($"Revision {current.Id} of contract {contract.Id} is missing.");
        var dto = ContractDto.From(contract, revision).For(SensitiveDataMasking.CanReadSensitive(http, contract.OwnerUnitPath), IsPartner(http));
        return dto with { Actions = ActionsOf(contract, http) };
    }

    /// <summary>ORG-8: the caller is a partner, as OpenFGA says (ORG-17).</summary>
    internal static bool IsPartner(HttpContext http) =>
        CallerAccess.Of(http) is var access && access.Has(AccessModel.AccountRelations.Partner) && !access.Has(AccessModel.AccountRelations.Staff);

    /// <summary>ORG-20: the steps the endpoints of the contract would accept from the caller now.</summary>
    private static IReadOnlyList<ContractAction> ActionsOf(Contract contract, HttpContext http)
    {
        var concluding = RecordActions.May(http, Policies.ContractConclude, contract.OwnerUnitPath);
        var terminating = RecordActions.May(http, Policies.ContractTerminate, contract.OwnerUnitPath);
        var revising = RecordActions.May(http, Policies.ContractRevise, contract.OwnerUnitPath);
        var status = contract.Status;
        return RecordActions.Of(
            (ContractAction.Activate, concluding && status == ContractStatus.Signed),
            (ContractAction.Complete, terminating && status == ContractStatus.Active),
            (ContractAction.BuyOut, terminating && status == ContractStatus.Active),
            (ContractAction.Terminate, terminating && status is ContractStatus.Signed or ContractStatus.Active),
            (ContractAction.Revise, revising && !contract.IsClosed));
    }

    /// <summary>
    /// A revision appended in this session: the inline projection stores it when the transaction commits, after the
    /// endpoint has answered.
    /// </summary>
    private static Revision? Pending(IQuerySession session, long contractId, long revisionId) =>
        session is IDocumentSession writing
            ? writing.PendingChanges.Streams()
                .SelectMany(s => s.Events)
                .Select(e => e.Data)
                .OfType<RevisionRecorded>()
                .Where(r => r.RevisionId == revisionId)
                .Select(r => Revision.From(contractId, r))
                .FirstOrDefault()
            : null;

    internal static int? ExpectedVersion(HttpRequest http)
    {
        var header = http.Headers.IfMatch.ToString().Trim();
        if (header.StartsWith("W/", StringComparison.Ordinal))
        {
            header = header[2..];
        }

        return int.TryParse(header.Trim('"'), NumberStyles.None, CultureInfo.InvariantCulture, out var version) ? version : null;
    }

    internal static Actor Author(ClaimsPrincipal user) =>
        new(user.FindFirst("sub")?.Value, user.FindFirst("name")?.Value ?? user.Identity?.Name);

    /// <summary>How the audit journal names a contract (CMN-3).</summary>
    internal const string AuditRoot = $"{ContractsModule.Schema}.{nameof(Contract)}";

    internal static DateOnly Today(TimeProvider clock) => DateOnly.FromDateTime(clock.GetLocalNow().Date);
}
