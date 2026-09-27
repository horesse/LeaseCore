using Hindsight;
using LeaseCore.Billing.Contracts;
using LeaseCore.Documents;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Infrastructure.Security;
using LeaseCore.Infrastructure.Web;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Persistence;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Masking;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Wolverine;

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
        .Column("Комплаенс", p => p.Compliance, c => ComplianceLabels.GetValueOrDefault(c, c.ToString()), width: 18)
        .Column("Договоры", p => p.Contracts, XlsxFormat.Integer, 10)
        .Column("С просрочкой", p => p.OverdueContracts, XlsxFormat.Integer, 12);

    /// <summary>
    /// SRC-1: the register's filters and order, shared by the page and the export. The role counts (the register's
    /// tabs) are taken with every filter but the role.
    /// </summary>
    private static async Task<(List<Party> Rows, PartyRoleCounts Counts)> ListAsync(
        PartiesDbContext db, IMessageBus bus, UnitScope scope, PartyFilter filter, string? sort, bool? desc, CancellationToken ct)
    {
        var query = db.Parties.AsNoTracking();
        if (filter.Kind is { Length: > 0 } kinds)
        {
            query = query.Where(p => kinds.Contains(p.Kind));
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim();
            query = query.Where(p => EF.Functions.ILike(p.DisplayName, $"%{term}%") || p.Unp == term.ToUpperInvariant());
        }

        if (filter.Compliance is { } compliance)
        {
            query = query.Where(p => p.Compliance == compliance);
        }

        // The unit with its subunits, as visibility itself works (ORG-4).
        if (filter.UnitId is { } unitId)
        {
            var path = await db.OrgUnits.Where(u => u.Id == unitId).Select(u => (LTree?)u.Path).SingleOrDefaultAsync(ct);
            query = path is { } unitPath ? query.Where(p => p.OwnerUnitPath.IsDescendantOf(unitPath)) : query.Where(p => false);
        }

        if (filter.Overdue == true)
        {
            // E7: a partner never sees overdue amounts, so it cannot filter by them either.
            if (scope.IsPartner)
            {
                throw new ForbiddenException("Просрочка по договорам партнёру недоступна.");
            }

            var overdue = await bus.InvokeAsync<ClientAccountStats>(new GetClientAccountStats(null, OverdueOnly: true, scope.RequireViewer()), ct);
            var ids = overdue.Clients.Select(c => c.ClientId).ToList();
            query = query.Where(p => ids.Contains(p.Id));
        }

        // Roles are a small jsonb list; filtering them in memory keeps the query simple for day 2.
        var rows = await Sort(query, sort, desc ?? false).ToListAsync(ct);
        var counts = new PartyRoleCounts(
            rows.Count,
            rows.Count(p => p.HasRole(PartyRoleKind.Client)),
            rows.Count(p => p.HasRole(PartyRoleKind.Partner)),
            rows.Count(p => p.HasRole(PartyRoleKind.Employee)));
        return (filter.Role is { } role ? rows.Where(p => p.HasRole(role)).ToList() : rows, counts);
    }

    private static PartyListItem ToListItem(Party p, ClientAccountStat? stat) => new(
        p.Id, p.Kind, p.DisplayName, p.Unp, p.Roles, p.Compliance, p.OwnerUnitId, p.Organization?.HeadName, stat?.Contracts ?? 0,
        stat?.OverdueContracts ?? 0);

    public static void Map(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/parties").WithTags("Parties");

        group.MapGet("/", async (
                PartiesDbContext db, IMessageBus bus, UnitScope scope, [AsParameters] PartyFilter filter, string? sort, bool? desc, int? page,
                int? pageSize, CancellationToken ct) =>
            {
                var size = Math.Clamp(pageSize ?? 20, 1, 200);
                var number = Math.Max(page ?? 1, 1);

                var (rows, counts) = await ListAsync(db, bus, scope, filter, sort, desc, ct);
                var pageRows = rows.Skip((number - 1) * size).Take(size).ToList();
                var stats = await StatsAsync(bus, scope, pageRows, ct);
                var items = pageRows.Select(p => ToListItem(p, stats.GetValueOrDefault(p.Id))).ToList();
                return new PartyPage(items, rows.Count, number, size, counts);
            })
            .RequireAuthorization(Policies.Workspace);

        // SRC-4: the register with the same filters and order, as xlsx.
        group.MapGet("/export", async (
                PartiesDbContext db, IMessageBus bus, UnitScope scope, [AsParameters] PartyFilter filter, string? sort, bool? desc, HttpContext http,
                TimeProvider clock, CancellationToken ct) =>
            {
                var (rows, _) = await ListAsync(db, bus, scope, filter, sort, desc, ct);
                var exported = rows.Take(XlsxExport<PartyListItem>.MaxRows).ToList();
                var stats = await StatsAsync(bus, scope, exported, ct);
                return Export.File(
                    http, "Лица", exported.Select(p => ToListItem(p, stats.GetValueOrDefault(p.Id))), DateOnly.FromDateTime(clock.GetLocalNow().DateTime));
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
                long id, PartiesDbContext db, HttpContext http, CancellationToken ct) =>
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
                                .Select(c => MaskChange(new PartyChangeDto(c.Path, c.OldValue, c.NewValue), http))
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

        // PER-5, ORG-7: the answer names only the serving unit; the party itself only when the caller already sees it.
        group.MapPost("/check-duplicate", async (CheckDuplicateRequest request, DuplicateCheck duplicates, PartiesDbContext db, CancellationToken ct) =>
            {
                var found = await duplicates.FindAsync(request.Unp, request.DocumentType, request.DocumentNumber, null, ct);
                if (found is null)
                {
                    return new DuplicateCheckResult(false, null, null, null, null);
                }

                var visible = await db.Parties.AsNoTracking().Where(p => p.Id == found.Value.PartyId).SingleOrDefaultAsync(ct);
                return new DuplicateCheckResult(true, found.Value.UnitName, visible?.Id, visible?.DisplayName, visible?.Roles);
            })
            .RequireAuthorization(Policies.Origination);
    }

    /// <summary>
    /// ORG-9: the scalar sensitive fields of a party as diff paths. Lists (contacts, addresses, accounts) are records
    /// with <see cref="SensitiveAttribute"/> fields of their own and are masked when serialized.
    /// </summary>
    private static readonly Dictionary<string, MaskMode> SensitivePaths = new(StringComparer.Ordinal)
    {
        ["Person.BirthDate"] = MaskMode.Full,
        ["Person.DocumentNumber"] = MaskMode.Partial,
        ["Compliance"] = MaskMode.Full,
    };

    private static PartyChangeDto MaskChange(PartyChangeDto change, HttpContext http)
    {
        if (!SensitivePaths.TryGetValue(change.Path, out var mode) || SensitiveDataMasking.CanReadSensitive(http))
        {
            return change;
        }

        static object? Hide(object? value, MaskMode mode) => value switch
        {
            null => null,
            string text => Mask.Apply(text, mode),
            _ => Mask.Hidden,
        };
        return change with { OldValue = Hide(change.OldValue, mode), NewValue = Hide(change.NewValue, mode) };
    }

    /// <summary>The «Договоры» column: contract accounts of the clients among <paramref name="parties"/>.</summary>
    private static async Task<Dictionary<long, ClientAccountStat>> StatsAsync(IMessageBus bus, UnitScope scope, List<Party> parties, CancellationToken ct)
    {
        var clients = parties.Where(p => p.HasRole(PartyRoleKind.Client)).Select(p => p.Id).ToList();
        if (clients.Count == 0)
        {
            return [];
        }

        var stats = await bus.InvokeAsync<ClientAccountStats>(new GetClientAccountStats(clients, OverdueOnly: false, scope.RequireViewer()), ct);

        // E7: a partner sees how many contracts, not which of them are overdue.
        return stats.Clients.ToDictionary(c => c.ClientId, c => scope.IsPartner ? c with { OverdueContracts = 0 } : c);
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
