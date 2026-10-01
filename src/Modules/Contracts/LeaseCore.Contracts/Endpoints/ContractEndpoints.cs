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
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using Wolverine.EntityFrameworkCore;

namespace LeaseCore.Contracts.Endpoints;

/// <summary>
/// CTR-1, CTR-2, CTR-7. Visibility (ORG-4) comes from the global filter on contracts: an invisible contract is a 404,
/// and so are its revisions. Revisions are read-only here: a signed revision never changes; supplementary agreements
/// are made in <see cref="RevisionEndpoints"/>.
/// </summary>
internal static class ContractEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/contracts").WithTags("Contracts");

        group.MapGet("/", async (
                ContractsDbContext db, string? number, string? client, long? productId, long? applicationId, ContractStatus? status,
                DateOnly? signedFrom, DateOnly? signedTo, int? page, int? pageSize, CancellationToken ct) =>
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
            })
            .RequireAuthorization(Policies.Workspace);

        group.MapGet("/{id:long}", async Task<Results<Ok<ContractDto>, NotFound>> (long id, ContractsDbContext db, HttpResponse response, CancellationToken ct) =>
            {
                var contract = await db.Contracts.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct);
                return contract is null ? TypedResults.NotFound() : TypedResults.Ok(await ToDtoAsync(db, contract, response, ct));
            })
            .RequireAuthorization(Policies.Workspace);

        // PRD-8: «Как оплатить»: the methods of the contract's unit (ORG-16) with what its product changes.
        group.MapGet("/{id:long}/payment-methods", async Task<Results<Ok<ContractPaymentMethods>, NotFound>> (
                long id, ContractsDbContext db, ContractPaymentResolver resolver, CancellationToken ct) =>
            {
                var contract = await db.Contracts.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct);
                return contract is null ? TypedResults.NotFound() : TypedResults.Ok(await resolver.ResolveAsync(contract, ct));
            })
            .RequireAuthorization(Policies.Workspace);

        // CMN-3: the «История» tab: every audited change of the contract, its revisions, drafts and printed documents.
        group.MapGet("/{id:long}/audit", async Task<Results<Ok<IReadOnlyList<AuditEntryDto>>, NotFound>> (
                long id, ContractsDbContext db, AuditLog audit, CancellationToken ct) =>
            {
                if (!await db.Contracts.AnyAsync(c => c.Id == id, ct))
                {
                    return TypedResults.NotFound();
                }

                return TypedResults.Ok(await audit.ForRootAsync(AuditRoot, id, ct));
            })
            .RequireAuthorization(Policies.Staff);

        // E4: what the parties, dictionaries and product say today about what the revision copied.
        group.MapGet("/{id:long}/changes", async Task<Results<Ok<IReadOnlyList<ContractChange>>, NotFound>> (
                long id, ContractsDbContext db, ContractChanges changes, TimeProvider clock, CancellationToken ct) =>
            {
                var contract = await db.Contracts.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct);
                if (contract is null)
                {
                    return TypedResults.NotFound();
                }

                var today = Today(clock);
                var revision = RevisionTimeline.Current(await db.Revisions.AsNoTracking().Where(r => r.ContractId == contract.Id).ToListAsync(ct), today);
                return TypedResults.Ok(await changes.FindAsync(contract, revision, today, ct));
            })
            .RequireAuthorization(Policies.Staff);

        // CTR-1, CTR-2: what the conclusion dialog shows: the number pattern and what stops the conclusion.
        group.MapGet("/conclusion-preview", async (long applicationId, DateOnly? signedOn, ContractConclusion conclusion, TimeProvider clock, CancellationToken ct) =>
            {
                var today = Today(clock);
                return await conclusion.PreviewAsync(applicationId, signedOn ?? today, today, ct);
            })
            .RequireAuthorization(Policies.DealManager);

        group.MapPost("/", async (
                ConcludeContractRequest request, ContractConclusion conclusion, ContractsDbContext db, TimeProvider clock, ClaimsPrincipal user,
                HttpResponse response, CancellationToken ct) =>
            {
                var today = Today(clock);
                var contract = await conclusion.ConcludeAsync(request.ApplicationId, request.SignedOn ?? today, today, Author(user), clock.GetUtcNow(), ct);
                return TypedResults.Created($"/api/contracts/{contract.Id}", await ToDtoAsync(db, contract, response, ct));
            })
            .RequireAuthorization(Policies.DealManager);

        MapAction(group, "activate", (contract, request, actor, now, today) =>
            contract.Activate(request.Date ?? today, request.Comment, actor, now, today));
        MapAction(group, "complete", (contract, request, actor, now, today) =>
            contract.Complete(request.Date ?? today, request.Comment, actor, now, today));
        MapAction(group, "buyout", (contract, request, actor, now, today) =>
            contract.BuyOut(request.Date ?? today, request.Comment, actor, now, today));
        MapAction(group, "terminate", (contract, request, actor, now, today) =>
            contract.Terminate(request.Date ?? today, request.Comment, actor, now, today));
    }

    /// <summary>CTR-7: a lifecycle step with its business date; <c>If-Match</c> is checked when sent.</summary>
    private static void MapAction(
        RouteGroupBuilder group, string action, Action<Contract, ContractActionRequest, Actor, DateTimeOffset, DateOnly> change) =>
        group.MapPost($"/{{id:long}}/{action}", async Task<Results<Ok<ContractDto>, NotFound>> (
                long id, ContractActionRequest? request, HttpRequest http, IDbContextOutbox<ContractsDbContext> outbox, TimeProvider clock,
                ILogger<Contract> logger, CancellationToken ct) =>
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
            })
            .RequireAuthorization(Policies.DealManager);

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
