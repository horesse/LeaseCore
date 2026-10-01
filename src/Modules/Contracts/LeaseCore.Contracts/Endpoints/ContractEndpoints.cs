using System.Globalization;
using System.Security.Claims;
using LeaseCore.Contracts.Conclusion;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Payments;
using LeaseCore.Contracts.Persistence;
using LeaseCore.Contracts.Revisions;
using LeaseCore.Infrastructure.Auditing;
using LeaseCore.Infrastructure.Security;
using LeaseCore.Infrastructure.Web;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wolverine.Attributes;
using Wolverine.EntityFrameworkCore;
using Wolverine.Http;

namespace LeaseCore.Contracts.Endpoints;

/// <summary>
/// CTR-1, CTR-2, CTR-7. Visibility (ORG-4) comes from the global filter on contracts: an invisible contract is a 404,
/// and so are its revisions. Revisions are read-only here: a signed revision never changes; supplementary agreements
/// are made in <see cref="RevisionEndpoints"/>.
/// </summary>
[Tags("Contracts")]
[NonTransactional]
public static class ContractEndpoints
{
    [WolverineGet("/api/contracts")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<PagedResult<ContractListItem>> List(
        ContractsDbContext db, string? number, string? client, long? productId, long? applicationId, ContractStatus? status,
        DateOnly? signedFrom, DateOnly? signedTo, int? page, int? pageSize, CancellationToken ct)
    {
        var size = Math.Clamp(pageSize ?? 50, 1, 200);
        var current = Math.Max(page ?? 1, 1);
        var query = db.Contracts.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(number))
        {
            query = query.Where(c => EF.Functions.ILike(c.Number, $"%{number.Trim()}%"));
        }

        if (!string.IsNullOrWhiteSpace(client))
        {
            query = query.Where(c => EF.Functions.ILike(c.ClientName, $"%{client.Trim()}%"));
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
            .Select(c => new ContractListItem(
                c.Id, c.Number, c.SignedOn, c.Status, c.Compliance, c.ProductId, c.ProductName, c.ClientId, c.ClientName, c.ApplicationId,
                c.ApplicationNumber, c.Currency, c.Cost, c.Financed, c.OwnerUnitId))
            .ToListAsync(ct);
        return new PagedResult<ContractListItem>(items, total, current, size);
    }

    [WolverineGet("/api/contracts/{id:long}")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<Results<Ok<ContractDto>, NotFound>> Get(
        long id, ContractsDbContext db, HttpResponse response, CancellationToken ct)
    {
        var contract = await db.Contracts.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct);
        return contract is null ? TypedResults.NotFound() : TypedResults.Ok(await ToDtoAsync(db, contract, response, ct));
    }

    // PRD-8: «Как оплатить»: the methods of the contract's unit (ORG-16) with what its product changes.
    [WolverineGet("/api/contracts/{id:long}/payment-methods")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<Results<Ok<ContractPaymentMethods>, NotFound>> GetPaymentMethods(
        long id, ContractsDbContext db, ContractPaymentResolver resolver, CancellationToken ct)
    {
        var contract = await db.Contracts.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct);
        return contract is null ? TypedResults.NotFound() : TypedResults.Ok(await resolver.ResolveAsync(contract, ct));
    }

    // CMN-3: the «История» tab: every audited change of the contract, its revisions, drafts and printed documents.
    [WolverineGet("/api/contracts/{id:long}/audit")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<Results<Ok<IReadOnlyList<AuditEntryDto>>, NotFound>> GetAudit(
        long id, ContractsDbContext db, AuditLog audit, CancellationToken ct)
    {
        if (!await db.Contracts.AnyAsync(c => c.Id == id, ct))
        {
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(await audit.ForRootAsync(AuditRoot, id, ct));
    }

    // E4: what the parties, dictionaries and product say today about what the revision copied.
    [WolverineGet("/api/contracts/{id:long}/changes")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<Results<Ok<IReadOnlyList<ContractChange>>, NotFound>> GetChanges(
        long id, ContractsDbContext db, ContractChanges changes, TimeProvider clock, CancellationToken ct)
    {
        var contract = await db.Contracts.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct);
        if (contract is null)
        {
            return TypedResults.NotFound();
        }

        var today = Today(clock);
        var revision = RevisionTimeline.Current(await db.Revisions.AsNoTracking().Where(r => r.ContractId == contract.Id).ToListAsync(ct), today);
        return TypedResults.Ok(await changes.FindAsync(contract, revision, today, ct));
    }

    // CTR-1, CTR-2: what the conclusion dialog shows: the number pattern and what stops the conclusion.
    [WolverineGet("/api/contracts/conclusion-preview")]
    [Authorize(Policy = Policies.DealManager)]
    public static async Task<ConclusionPreview> PreviewConclusion(
        long applicationId, DateOnly? signedOn, ContractConclusion conclusion, TimeProvider clock, CancellationToken ct)
    {
        var today = Today(clock);
        return await conclusion.PreviewAsync(applicationId, signedOn ?? today, today, ct);
    }

    [WolverinePost("/api/contracts")]
    [Authorize(Policy = Policies.DealManager)]
    public static async Task<Created<ContractDto>> Conclude(
        ConcludeContractRequest request, ContractConclusion conclusion, ContractsDbContext db, TimeProvider clock, ClaimsPrincipal user,
        HttpResponse response, CancellationToken ct)
    {
        var today = Today(clock);
        var contract = await conclusion.ConcludeAsync(request.ApplicationId, request.SignedOn ?? today, today, Author(user), clock.GetUtcNow(), ct);
        return TypedResults.Created($"/api/contracts/{contract.Id}", await ToDtoAsync(db, contract, response, ct));
    }

    [WolverinePost("/api/contracts/{id:long}/activate")]
    [Authorize(Policy = Policies.DealManager)]
    public static Task<Results<Ok<ContractDto>, NotFound>> Activate(
        long id, HttpRequest http, IDbContextOutbox<ContractsDbContext> outbox, TimeProvider clock, ILogger<Contract> logger,
        CancellationToken ct) =>
        ChangeStatusAsync(id, http, outbox, clock, logger, (contract, request, actor, now, today) =>
            contract.Activate(request.Date ?? today, request.Comment, actor, now, today), ct);

    [WolverinePost("/api/contracts/{id:long}/complete")]
    [Authorize(Policy = Policies.DealManager)]
    public static Task<Results<Ok<ContractDto>, NotFound>> Complete(
        long id, HttpRequest http, IDbContextOutbox<ContractsDbContext> outbox, TimeProvider clock, ILogger<Contract> logger,
        CancellationToken ct) =>
        ChangeStatusAsync(id, http, outbox, clock, logger, (contract, request, actor, now, today) =>
            contract.Complete(request.Date ?? today, request.Comment, actor, now, today), ct);

    [WolverinePost("/api/contracts/{id:long}/buyout")]
    [Authorize(Policy = Policies.DealManager)]
    public static Task<Results<Ok<ContractDto>, NotFound>> BuyOut(
        long id, HttpRequest http, IDbContextOutbox<ContractsDbContext> outbox, TimeProvider clock, ILogger<Contract> logger,
        CancellationToken ct) =>
        ChangeStatusAsync(id, http, outbox, clock, logger, (contract, request, actor, now, today) =>
            contract.BuyOut(request.Date ?? today, request.Comment, actor, now, today), ct);

    [WolverinePost("/api/contracts/{id:long}/terminate")]
    [Authorize(Policy = Policies.DealManager)]
    public static Task<Results<Ok<ContractDto>, NotFound>> Terminate(
        long id, HttpRequest http, IDbContextOutbox<ContractsDbContext> outbox, TimeProvider clock, ILogger<Contract> logger,
        CancellationToken ct) =>
        ChangeStatusAsync(id, http, outbox, clock, logger, (contract, request, actor, now, today) =>
            contract.Terminate(request.Date ?? today, request.Comment, actor, now, today), ct);

    /// <summary>CTR-7: a lifecycle step with its business date (the body is optional); <c>If-Match</c> is checked when sent.</summary>
    private static async Task<Results<Ok<ContractDto>, NotFound>> ChangeStatusAsync(
        long id, HttpRequest http, IDbContextOutbox<ContractsDbContext> outbox, TimeProvider clock, ILogger<Contract> logger,
        Action<Contract, ContractActionRequest, Actor, DateTimeOffset, DateOnly> change, CancellationToken ct)
    {
        var db = outbox.DbContext;
        var contract = await db.Contracts.SingleOrDefaultAsync(c => c.Id == id, ct);
        if (contract is null)
        {
            return TypedResults.NotFound();
        }

        if (ExpectedVersion(http) is { } expected)
        {
            contract.EnsureVersion(expected);
        }

        var request = await OptionalBody.ReadAsync<ContractActionRequest>(http, ct);
        var from = contract.Status;
        change(contract, request ?? new ContractActionRequest(null, null), Author(http.HttpContext.User), clock.GetUtcNow(), Today(clock));

        // SRC-1: the register follows the status through the outbox; Informing writes to the client about it.
        await outbox.PublishAsync(new ContractChanged(contract.Id));
        if (contract.Status != from)
        {
            await outbox.PublishAsync(new ContractStatusChanged(contract.Id, contract.Status.ToString(), contract.History[^1].On));
        }

        await outbox.SaveChangesAndFlushMessagesAsync(ct);
        ContractsLog.StatusChanged(logger, contract.Number, contract.Id, from.ToString(), contract.Status.ToString());
        return TypedResults.Ok(await ToDtoAsync(db, contract, http.HttpContext.Response, ct));
    }

    internal static async Task<ContractDto> ToDtoAsync(ContractsDbContext db, Contract contract, HttpResponse response, CancellationToken ct)
    {
        response.Headers.ETag = $"\"{contract.Version.ToString(CultureInfo.InvariantCulture)}\"";
        var revisions = await db.Revisions.AsNoTracking().Where(r => r.ContractId == contract.Id).ToListAsync(ct);
        var draft = await db.RevisionDrafts.AsNoTracking().SingleOrDefaultAsync(d => d.ContractId == contract.Id && d.Status == DraftStatus.Open, ct);
        var http = response.HttpContext;
        var today = Today(http.RequestServices.GetRequiredService<TimeProvider>());
        return ContractDto.From(contract, RevisionTimeline.Current(revisions, today), revisions, draft)
            .For(SensitiveDataMasking.CanReadSensitive(http), http.User.IsInRole(Roles.Partner));
    }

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
