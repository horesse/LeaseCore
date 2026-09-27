using Hindsight;
using LeaseCore.Documents;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Infrastructure.Web;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Persistence;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Parties.Endpoints;

/// <summary>PER-1–5. Visibility (ORG-4) comes from the global filter: an invisible party is a 404.</summary>
internal static class PartyEndpoints
{
    /// <summary>SRC-1: sorting by a register column; by name when none is given, ties by id.</summary>
    private static IQueryable<Party> Sort(IQueryable<Party> query, string? sort, bool descending)
    {
        IOrderedQueryable<Party> ordered = sort?.ToUpperInvariant() switch
        {
            null or "" or "NAME" => descending ? query.OrderByDescending(p => p.DisplayName) : query.OrderBy(p => p.DisplayName),
            "UNP" => descending ? query.OrderByDescending(p => p.Unp) : query.OrderBy(p => p.Unp),
            "KIND" => descending ? query.OrderByDescending(p => p.Kind) : query.OrderBy(p => p.Kind),
            _ => throw new DomainException($"Сортировка «{sort}» не поддерживается."),
        };
        return descending ? ordered.ThenByDescending(p => p.Id) : ordered.ThenBy(p => p.Id);
    }

    private static readonly Dictionary<PartyKind, string> KindLabels = new()
    {
        [PartyKind.Individual] = "Физлицо",
        [PartyKind.Entrepreneur] = "ИП",
        [PartyKind.Organization] = "Юрлицо",
    };

    private static readonly Dictionary<PartyRoleKind, string> RoleLabels = new()
    {
        [PartyRoleKind.Client] = "клиент",
        [PartyRoleKind.Partner] = "партнёр",
        [PartyRoleKind.Employee] = "сотрудник",
    };

    private static readonly Dictionary<ComplianceStatus, string> ComplianceLabels = new()
    {
        [ComplianceStatus.NotChecked] = "не проверен",
        [ComplianceStatus.Approved] = "одобрен",
        [ComplianceStatus.ManualReview] = "на ручной проверке",
        [ComplianceStatus.Rejected] = "отклонён",
    };

    private static readonly XlsxExport<PartyListItem> Export = new XlsxExport<PartyListItem>()
        .Column("Наименование", p => p.DisplayName, width: 40)
        .Column("Вид", p => p.Kind, k => KindLabels.GetValueOrDefault(k, k.ToString()), width: 10)
        .Column("УНП", p => p.Unp, width: 12)
        .Column("Роли", p => p.Roles, r => string.Join(", ", r.Select(x => RoleLabels.GetValueOrDefault(x.Kind, x.Kind.ToString()))), width: 24)
        .Column("Комплаенс", p => p.Compliance, c => ComplianceLabels.GetValueOrDefault(c, c.ToString()), width: 18);

    /// <summary>SRC-1: the register's filters and order, shared by the page and the export.</summary>
    private static async Task<List<Party>> ListAsync(
        PartiesDbContext db, string? search, PartyRoleKind? role, PartyKind? kind, string? sort, bool? desc, CancellationToken ct)
    {
        var query = db.Parties.AsNoTracking();
        if (kind is not null)
        {
            query = query.Where(p => p.Kind == kind);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(p => EF.Functions.ILike(p.DisplayName, $"%{term}%") || p.Unp == term.ToUpperInvariant());
        }

        // Roles are a small jsonb list; filtering them in memory keeps the query simple for day 2.
        var rows = await Sort(query, sort, desc ?? false).ToListAsync(ct);
        return role is null ? rows : rows.Where(p => p.HasRole(role.Value)).ToList();
    }

    public static void Map(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/parties").WithTags("Parties");

        group.MapGet("/", async (
                PartiesDbContext db, string? search, PartyRoleKind? role, PartyKind? kind, string? sort, bool? desc, int? page, int? pageSize,
                CancellationToken ct) =>
            {
                var size = Math.Clamp(pageSize ?? 20, 1, 200);
                var number = Math.Max(page ?? 1, 1);

                var rows = await ListAsync(db, search, role, kind, sort, desc, ct);
                var items = rows.Skip((number - 1) * size).Take(size)
                    .Select(p => new PartyListItem(p.Id, p.Kind, p.DisplayName, p.Unp, p.Roles, p.Compliance, p.OwnerUnitId))
                    .ToList();
                return new PagedResult<PartyListItem>(items, rows.Count, number, size);
            })
            .RequireAuthorization(Policies.Workspace);

        // SRC-4: the register with the same filters and order, as xlsx.
        group.MapGet("/export", async (
                PartiesDbContext db, string? search, PartyRoleKind? role, PartyKind? kind, string? sort, bool? desc, HttpContext http, TimeProvider clock,
                CancellationToken ct) =>
            {
                var rows = (await ListAsync(db, search, role, kind, sort, desc, ct))
                    .Take(XlsxExport<PartyListItem>.MaxRows)
                    .Select(p => new PartyListItem(p.Id, p.Kind, p.DisplayName, p.Unp, p.Roles, p.Compliance, p.OwnerUnitId));
                return Export.File(http, "Лица", rows, DateOnly.FromDateTime(clock.GetLocalNow().DateTime));
            })
            .RequireAuthorization(Policies.Workspace);

        group.MapGet("/{id:long}", async Task<Results<Ok<PartyDto>, NotFound>> (
                long id, DateTimeOffset? asOf, PartiesDbContext db, CancellationToken ct) =>
            {
                // PER-4: the party as it was stored at a moment. Hindsight's AsOf does not apply global query
                // filters, so visibility (ORG-4) is checked against the current record first, as for history.
                if (!await db.Parties.AnyAsync(p => p.Id == id, ct))
                {
                    return TypedResults.NotFound();
                }

                var source = asOf is { } at ? db.Parties.AsOf(at) : db.Parties.AsNoTracking();
                var party = await source.SingleOrDefaultAsync(p => p.Id == id, ct);
                return party is null ? TypedResults.NotFound() : TypedResults.Ok(PartyDto.From(party));
            })
            .RequireAuthorization(Policies.Workspace);

        group.MapGet("/{id:long}/history", async Task<Results<Ok<List<PartyVersionDto>>, NotFound>> (
                long id, PartiesDbContext db, CancellationToken ct) =>
            {
                if (!await db.Parties.AnyAsync(p => p.Id == id, ct))
                {
                    return TypedResults.NotFound();
                }

                var versions = await db.History<Party>()
                    .Where(v => v.Entity.Id == id && v.Operation != VersionOperation.Delete)
                    .OrderBy(v => v.ValidFrom)
                    .ToListAsync(ct);

                // Hindsight Diff: the fields each edit changed; the first version is the creation itself.
                var result = versions.Select((version, i) => new PartyVersionDto(
                        version.ValidFrom,
                        version.ValidTo,
                        version.Operation.ToString(),
                        version.ChangedBy,
                        version.ChangedByName,
                        version.Entity.DisplayName,
                        i == 0
                            ? []
                            : db.Diff(versions[i - 1], version)
                                .Select(c => new PartyChangeDto(c.Path, c.OldValue, c.NewValue))
                                .ToList()))
                    .Reverse()
                    .ToList();
                return TypedResults.Ok(result);
            })
            .RequireAuthorization(Policies.Staff);

        group.MapPost("/", async (
                SavePartyRequest request, PartiesDbContext db, DuplicateCheck duplicates, UnitScope scope, CancellationToken ct) =>
            {
                // ORG-8: an agent brings in clients only; the client goes to the agent's unit and the agent sees it.
                scope.EnsureNotSupplierPartner();
                if (scope.IsPartner && (request.Roles ?? []).Any(r => r.Kind != PartyRoleKind.Client))
                {
                    throw new ForbiddenException("Партнёр заводит только клиентов.");
                }

                var (unitId, unitPath) = scope.RequireUnit();
                await EnsureNoDuplicateAsync(duplicates, request, exceptPartyId: null, ct);

                var party = request.Kind switch
                {
                    PartyKind.Individual => Party.CreateIndividual(request.Person!.ToDomain(), unitId, unitPath),
                    PartyKind.Entrepreneur => Party.CreateEntrepreneur(request.Person!.ToDomain(), request.Unp!, unitId, unitPath),
                    _ => Party.CreateOrganization(request.Organization!.ToDomain(), request.Unp!, unitId, unitPath),
                };
                Apply(party, request);
                if (scope.PartnerId is { } partnerId)
                {
                    party.AssignRole(new PartyRole(PartyRoleKind.Client));
                    party.IntroduceBy(partnerId);
                }

                db.Parties.Add(party);
                await db.SaveChangesAsync(ct);
                return TypedResults.Created($"/api/parties/{party.Id}", PartyDto.From(party));
            })
            .Validate<SavePartyRequest>()
            .RequireAuthorization(Policies.Origination);

        // ORG-9: a caller without pii.read sees the sensitive fields masked, so it could only send the masks back.
        group.MapPut("/{id:long}", async Task<Results<Ok<PartyDto>, NotFound>> (
                long id, SavePartyRequest request, PartiesDbContext db, DuplicateCheck duplicates, CancellationToken ct) =>
            {
                var party = await db.Parties.SingleOrDefaultAsync(p => p.Id == id, ct);
                if (party is null)
                {
                    return TypedResults.NotFound();
                }

                if (party.Kind != request.Kind)
                {
                    throw new DomainException("Тип лица (физлицо, ИП, юрлицо) изменить нельзя.");
                }

                await EnsureNoDuplicateAsync(duplicates, request, exceptPartyId: id, ct);
                party.UpdateDetails(request.Person?.ToDomain(), request.Organization?.ToDomain(), request.Unp);
                Apply(party, request);

                await db.SaveChangesAsync(ct);
                return TypedResults.Ok(PartyDto.From(party));
            })
            .Validate<SavePartyRequest>()
            .RequireAuthorization(Policies.DealManager, Policies.PiiRead);

        group.MapPost("/check-duplicate", async (CheckDuplicateRequest request, DuplicateCheck duplicates, CancellationToken ct) =>
            {
                var unit = await duplicates.FindServingUnitAsync(request.Unp, request.DocumentType, request.DocumentNumber, null, ct);
                return new DuplicateCheckResult(unit is not null, unit);
            })
            .RequireAuthorization(Policies.Origination);
    }

    private static void Apply(Party party, SavePartyRequest request)
    {
        foreach (var role in request.Roles ?? [])
        {
            party.AssignRole(role);
        }

        party.SetContacts(request.Contacts ?? [], request.Addresses ?? [], request.BankAccounts ?? []);
    }

    private static async Task EnsureNoDuplicateAsync(DuplicateCheck duplicates, SavePartyRequest request, long? exceptPartyId, CancellationToken ct)
    {
        var unit = await duplicates.FindServingUnitAsync(
            request.Unp, request.Person?.DocumentType, request.Person?.DocumentNumber, exceptPartyId, ct);
        if (unit is not null)
        {
            throw new ConflictException($"Лицо с такими УНП или документом уже обслуживается в подразделении «{unit}».");
        }
    }
}
