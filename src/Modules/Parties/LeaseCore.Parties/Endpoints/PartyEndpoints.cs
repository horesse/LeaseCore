using Hindsight;
using LeaseCore.Billing.Contracts;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Documents;
using LeaseCore.Infrastructure.Notifications;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Infrastructure.Security;
using LeaseCore.Infrastructure.Web;
using LeaseCore.Origination.Contracts;
using LeaseCore.Parties.Contracts;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Persistence;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Masking;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Wolverine;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Parties.Endpoints;

/// <summary>PER-1–5. Visibility (ORG-4) comes from the global filter: an invisible party is a 404.</summary>
[Tags("Parties")]
public static class PartyEndpoints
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
        .Column("Ответственный", p => p.ManagerName, width: 24)
        .Column("Комплаенс", p => p.Compliance, c => ComplianceLabels.GetValueOrDefault(c, c.ToString()), width: 18)
        .Column("Договоры", p => p.Contracts, XlsxFormat.Integer, 10)
        .Column("С просрочкой", p => p.OverdueContracts, XlsxFormat.Integer, 12)
        .Column("Просрочка, BYN", p => p.OverdueByn, XlsxFormat.Money, 14);

    /// <summary>
    /// SRC-1: the register's filters and order, shared by the page and the export. The role counts (the role tabs) are
    /// taken with every filter but the role, the kind counts (the kind tabs) with every filter but the kind.
    /// </summary>
    private static async Task<(List<Party> Rows, PartyRoleCounts Counts, PartyKindCounts Kinds, List<string> Cities)> ListAsync(
        PartiesDbContext db, IMessageBus bus, UnitScope scope, PartyFilter filter, bool readsPii, string? sort, bool? desc, CancellationToken ct)
    {
        var query = db.Parties.AsNoTracking();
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

        // The clients an employee manages: the dismissal (design S8) names how many to hand over.
        if (filter.ManagerId is { } managerId)
        {
            query = query.Where(p => p.ManagerId == managerId);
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

        // Roles are a small jsonb list and kinds three values: both are counted and filtered in memory, as are the
        // addresses' cities.
        var sorted = await Sort(query, sort, desc ?? false).ToListAsync(ct);
        var cities = sorted.Select(p => CityOf(p, readsPii)).OfType<string>().Distinct().Order(StringComparer.CurrentCulture).ToList();
        var city = filter.City?.Trim();
        var all = string.IsNullOrEmpty(city)
            ? sorted
            : sorted.Where(p => string.Equals(CityOf(p, readsPii), city, StringComparison.CurrentCultureIgnoreCase)).ToList();
        bool KindMatches(Party p) => filter.Kind is not { Length: > 0 } kinds || kinds.Contains(p.Kind);
        bool RoleMatches(Party p) =>
            (filter.Role is not { } role || p.HasRole(role))
            && (filter.PartnerKind is not { } partnerKind || p.Roles.Any(r => r.Kind == PartyRoleKind.Partner && r.PartnerKind == partnerKind));

        var ofKind = all.Where(KindMatches).ToList();
        var counts = new PartyRoleCounts(
            ofKind.Count,
            ofKind.Count(p => p.HasRole(PartyRoleKind.Client)),
            ofKind.Count(p => p.HasRole(PartyRoleKind.Partner)),
            ofKind.Count(p => p.HasRole(PartyRoleKind.Employee)));
        var ofRole = all.Where(RoleMatches).ToList();
        var kindCounts = new PartyKindCounts(
            ofRole.Count,
            ofRole.Count(p => p.Kind == PartyKind.Individual),
            ofRole.Count(p => p.Kind == PartyKind.Entrepreneur),
            ofRole.Count(p => p.Kind == PartyKind.Organization));
        return (ofRole.Where(KindMatches).ToList(), counts, kindCounts, cities);
    }

    /// <summary>The city the register shows and filters by: the legal one, else the residence for a reader of pii (ORG-9).</summary>
    private static string? CityOf(Party p, bool readsPii) =>
        p.Addresses.FirstOrDefault(a => a.Kind == AddressKind.Legal)?.City
        ?? (readsPii ? p.Addresses.FirstOrDefault(a => a.Kind == AddressKind.Residence)?.City : null);

    private static PartyListItem ToListItem(Party p, RegisterStats stats, IReadOnlyDictionary<long, string> managers)
    {
        var stat = stats.Accounts.GetValueOrDefault(p.Id);
        var legal = p.Addresses.FirstOrDefault(a => a.Kind == AddressKind.Legal);
        var residence = legal is null ? p.Addresses.FirstOrDefault(a => a.Kind == AddressKind.Residence) : null;
        var agreement = p.Partner is { } partner && p.HasRole(PartyRoleKind.Partner)
            ? new PartnerAgreementSummary(partner.AgreementNumber, partner.AgreementValidUntil, partner.CommissionPercent)
            : null;
        return new PartyListItem(
            p.Id, p.Kind, p.DisplayName, p.Unp, p.Roles, p.Compliance, p.OwnerUnitId, p.Organization?.HeadName, stat?.Contracts ?? 0,
            stat?.OverdueContracts ?? 0, p.ManagerId is { } m ? managers.GetValueOrDefault(m) : null, (legal ?? residence)?.City,
            stat?.OverdueByn, agreement, stats.Applications.GetValueOrDefault(p.Id), stats.PartnerContracts.GetValueOrDefault(p.Id))
        {
            CityIsResidence = residence is not null,
        };
    }

    /// <summary>The names the card shows for the manager, the partner who brought the client and its contact person.</summary>
    internal static async Task<PartyNames> NamesAsync(PartiesDbContext db, Managers managersLookup, Party party, CancellationToken ct)
    {
        var managers = await managersLookup.NamesAsync([party.ManagerId], ct);
        string? partner = null;
        if (party.Client?.SourcePartnerId is { } partnerId)
        {
            partner = await managersLookup.PartnerNameAsync(partnerId, ct);
        }

        string? contact = null;
        if (party.Client?.ContactPersonId is { } contactId)
        {
            contact = await (from e in db.OrgEmployees.AsNoTracking()
                             join p in db.Parties.AsNoTracking() on e.PersonId equals p.Id
                             where e.Id == contactId && e.OrganizationId == party.Id
                             select p.DisplayName + " · " + e.Position).SingleOrDefaultAsync(ct);
        }

        return new PartyNames(party.ManagerId is { } m ? managers.GetValueOrDefault(m) : null, partner, contact);
    }

    [NonTransactional]
    [WolverineGet("/api/parties")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<PartyPage> List(
        PartiesDbContext db, Managers managers, IMessageBus bus, UnitScope scope, [AsParameters] PartyFilter filter, string? sort, bool? desc, int? page,
        int? pageSize, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        var size = Math.Clamp(pageSize ?? 20, 1, 200);
        var number = Math.Max(page ?? 1, 1);

        var (rows, counts, kinds, cities) = await ListAsync(db, bus, scope, filter, SensitiveDataMasking.CanReadSensitive(http), sort, desc, ct);
        var pageRows = rows.Skip((number - 1) * size).Take(size).ToList();
        var stats = await StatsAsync(bus, scope, clock, pageRows, ct);
        var names = await managers.NamesAsync(pageRows.Select(p => p.ManagerId), ct);
        var items = pageRows.Select(p => ToListItem(p, stats, names)).ToList();
        return new PartyPage(items, rows.Count, number, size, counts, kinds, cities);
    }

    // SRC-4: the register with the same filters and order, as xlsx.
    [NonTransactional]
    [WolverineGet("/api/parties/export")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<IResult> ExportXlsx(
        PartiesDbContext db, Managers managers, IMessageBus bus, UnitScope scope, [AsParameters] PartyFilter filter, string? sort, bool? desc,
        HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        var (rows, _, _, _) = await ListAsync(db, bus, scope, filter, SensitiveDataMasking.CanReadSensitive(http), sort, desc, ct);
        var exported = rows.Take(XlsxExport<PartyListItem>.MaxRows).ToList();
        var stats = await StatsAsync(bus, scope, clock, exported, ct);
        var names = await managers.NamesAsync(exported.Select(p => p.ManagerId), ct);
        return Export.File(http, "Лица", exported.Select(p => ToListItem(p, stats, names)), DateOnly.FromDateTime(clock.GetLocalNow().DateTime));
    }

    [NonTransactional]
    [WolverineGet("/api/parties/{id:long}")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<Results<Ok<PartyDto>, NotFound>> Get(
        long id, DateTimeOffset? asOf, PartiesDbContext db, Managers managers, HttpContext http, CancellationToken ct)
    {
        // PER-4: the party as it was stored at a moment. AsOf applies the visibility filter (ORG-4) to the stored
        // version, like any other query.
        var source = asOf is { } at ? db.Parties.AsOf(at) : db.Parties.AsNoTracking();
        var party = await source.SingleOrDefaultAsync(p => p.Id == id, ct);
        return party is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(PartyDto.From(party, asOf is null ? http : null, await NamesAsync(db, managers, party, ct)));
    }

    [NonTransactional]
    [WolverineGet("/api/parties/{id:long}/history")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<Results<Ok<List<PartyVersionDto>>, NotFound>> History(
        long id, PartiesDbContext db, HttpContext http, CancellationToken ct)
    {
        // History applies the visibility filter (ORG-4) to each version: no visible version means no visible party.
        var versions = await db.History<Party>()
            .Where(v => v.Entity.Id == id && v.Operation != VersionOperation.Delete)
            .OrderBy(v => v.ValidFrom)
            .ToListAsync(ct);
        if (versions.Count == 0)
        {
            return TypedResults.NotFound();
        }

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
                        .Where(c => c.Path is not (nameof(Party.EffectiveFrom) or nameof(Party.ChangeReason)))
                        .Select(c => MaskChange(new PartyChangeDto(c.Path, c.OldValue, c.NewValue), http))
                        .ToList(),
                version.Entity.EffectiveFrom,
                version.Entity.ChangeReason))
            .Reverse()
            .ToList();
        return TypedResults.Ok(result);
    }

    [WolverinePost("/api/parties")]
    [Authorize(Policy = Policies.PartyOriginate)]
    public static async Task<(Created<PartyDto>, OutgoingMessages)> Create(
        SavePartyRequest request, PartiesDbContext db, Managers managers, DuplicateCheck duplicates, UnitScope scope, HttpContext http,
        TimeProvider clock, CancellationToken ct)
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
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        if (scope.PartnerId is { } partnerId)
        {
            // An agent fills only the client itself: who serves it and how is the company's business.
            request = request with
            {
                Roles = [new PartyRole(PartyRoleKind.Client)],
                ManagerId = null,
                Client = new ClientProfile(Source: ClientSource.Partner, SourcePartnerId: partnerId),
                Partner = null,
            };
        }

        await ApplyAsync(db, managers, party, request, today, ct);
        db.Parties.Add(party);
        await db.SaveChangesAsync(ct);
        return (TypedResults.Created($"/api/parties/{party.Id}", PartyDto.From(party, http, await NamesAsync(db, managers, party, ct))), Messages(party, null, request, http, clock));
    }

    /// <summary>
    /// Design P8: «Отправить на проверку комплаенс сразу» — the compliance officers of the unit hear about a new client
    /// who waits for the check.
    /// </summary>
    private static OutgoingMessages Messages(Party party, bool? wasClient, SavePartyRequest request, HttpContext http, TimeProvider clock)
    {
        OutgoingMessages messages = [];
        if (request.RequestCompliance && party.HasRole(PartyRoleKind.Client) && wasClient != true && party.Compliance == ComplianceStatus.NotChecked)
        {
            messages.Add(new Notify(
                NotificationKind.ComplianceRequested,
                $"compliance-requested:{party.Id}",
                "Клиент ждёт комплаенс-проверки",
                party.DisplayName,
                $"/parties/{party.Id}",
                [Permissions.PartyCheck],
                party.OwnerUnitPath.ToString(),
                http.User.FindFirst("sub")?.Value,
                clock.GetUtcNow()));
        }

        return messages;
    }

    // ORG-9: a caller without pii.read sees the sensitive fields masked, so it could only send the masks back.
    [WolverinePut("/api/parties/{id:long}")]
    [Authorize(Policy = Policies.PartyWrite)]
    [Authorize(Policy = Policies.PartyPii)]
    public static async Task<(Results<Ok<PartyDto>, NotFound>, OutgoingMessages)> Update(
        long id, SavePartyRequest request, PartiesDbContext db, Managers managers, DuplicateCheck duplicates, TimeProvider clock, HttpContext http,
        CancellationToken ct)
    {
        var party = await db.Parties.SingleOrDefaultAsync(p => p.Id == id, ct);
        if (party is null)
        {
            return (TypedResults.NotFound(), []);
        }

        if (party.Kind != request.Kind)
        {
            throw new DomainException("Тип лица (физлицо, ИП, юрлицо) изменить нельзя.");
        }

        await EnsureNoDuplicateAsync(duplicates, request, exceptPartyId: id, ct);
        var emails = Emails(party);
        var wasClient = party.HasRole(PartyRoleKind.Client);
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        party.UpdateDetails(request.Person?.ToDomain(), request.Organization?.ToDomain(), request.Unp);
        await ApplyAsync(db, managers, party, request, today, ct);

        // The event commits with the party: letters that waited for an e-mail go only once it is saved.
        await db.SaveChangesAsync(ct);
        var messages = Messages(party, wasClient, request, http, clock);
        if (Emails(party).Except(emails, StringComparer.OrdinalIgnoreCase).Any())
        {
            messages.Add(new PartyEmailAdded(party.Id, clock.GetUtcNow()));
        }

        return (TypedResults.Ok(PartyDto.From(party, http, await NamesAsync(db, managers, party, ct))), messages);
    }

    private static List<string> Emails(Party party) =>
        [.. party.Contacts.Where(c => c.Kind == ContactKind.Email && !string.IsNullOrWhiteSpace(c.Value)).Select(c => c.Value.Trim())];

    // PER-5, ORG-7: the answer names only the serving unit; the party itself only when the caller already sees it.
    [WolverinePost("/api/parties/check-duplicate")]
    [Authorize(Policy = Policies.PartyOriginate)]
    public static async Task<DuplicateCheckResult> CheckDuplicate(
        CheckDuplicateRequest request, DuplicateCheck duplicates, PartiesDbContext db, CancellationToken ct)
    {
        var found = await duplicates.FindAsync(request.Unp, request.DocumentType, request.DocumentNumber, null, ct);
        if (found is null)
        {
            return new DuplicateCheckResult(false, null, null, null, null);
        }

        var visible = await db.Parties.AsNoTracking().Where(p => p.Id == found.Value.PartyId).SingleOrDefaultAsync(ct);
        return new DuplicateCheckResult(true, found.Value.UnitName, visible?.Id, visible?.DisplayName, visible?.Roles);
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

    /// <summary>
    /// The register's counters for <paramref name="parties"/>: contract accounts of the clients (the «Договоры» and
    /// «Просрочка» columns) and, design P3, recent applications and contracts of the partners.
    /// </summary>
    private static async Task<RegisterStats> StatsAsync(IMessageBus bus, UnitScope scope, TimeProvider clock, List<Party> parties, CancellationToken ct)
    {
        var clients = parties.Where(p => p.HasRole(PartyRoleKind.Client)).Select(p => p.Id).ToList();
        var partners = parties.Where(p => p.HasRole(PartyRoleKind.Partner)).Select(p => p.Id).ToList();
        var accounts = new Dictionary<long, ClientAccountStat>();
        if (clients.Count > 0)
        {
            var stats = await bus.InvokeAsync<ClientAccountStats>(new GetClientAccountStats(clients, OverdueOnly: false, scope.RequireViewer()), ct);

            // E7: a partner sees how many contracts, not which of them are overdue or by how much.
            accounts = stats.Clients.ToDictionary(c => c.ClientId, c => scope.IsPartner ? c with { OverdueContracts = 0, OverdueByn = null } : c);
        }

        if (partners.Count == 0)
        {
            return new RegisterStats(accounts, new Dictionary<long, int>(), new Dictionary<long, int>());
        }

        var since = DateOnly.FromDateTime(clock.GetLocalNow().DateTime).AddDays(-30);
        var applications = await bus.InvokeAsync<PartnerApplicationCounts>(new GetPartnerApplicationCounts(partners, since, scope.RequireViewer()), ct);
        var contracts = await bus.InvokeAsync<PartnerContractCounts>(new GetPartnerContractCounts(partners, scope.RequireViewer()), ct);
        return new RegisterStats(accounts, applications.Applications, contracts.Contracts);
    }

    private sealed record RegisterStats(
        IReadOnlyDictionary<long, ClientAccountStat> Accounts,
        IReadOnlyDictionary<long, int> Applications,
        IReadOnlyDictionary<long, int> PartnerContracts);

    private static async Task ApplyAsync(
        PartiesDbContext db, Managers managers, Party party, SavePartyRequest request, DateOnly today, CancellationToken ct)
    {
        foreach (var role in request.Roles ?? [])
        {
            party.AssignRole(role);
        }

        party.SetContacts(request.Contacts ?? [], request.Addresses ?? [], request.BankAccounts ?? []);

        if (request.ManagerId is { } managerId && managerId != party.ManagerId
            && !await managers.WorksAsync(managerId, today, ct))
        {
            throw new DomainException("Ответственный: выберите работающего сотрудника.");
        }

        party.AssignManager(request.ManagerId);

        var client = request.Client;
        if (client?.SourcePartnerId is { } introducer && introducer != party.Client?.SourcePartnerId)
        {
            if (await managers.PartnerNameAsync(introducer, ct) is null)
            {
                throw new DomainException("Клиента привёл партнёр, которого нет среди партнёров.");
            }
        }

        if (client?.ContactPersonId is { } contact && party.Id != 0
            && !await db.OrgEmployees.AnyAsync(e => e.Id == contact && e.OrganizationId == party.Id, ct))
        {
            throw new DomainException("Контактное лицо выбирается из сотрудников организации.");
        }

        if (client is not null)
        {
            client = client with
            {
                Since = client.Since ?? party.Client?.Since ?? today,
                SourcePartnerId = client.Source == ClientSource.Partner ? client.SourcePartnerId : null,
                ContactPersonId = party.Id == 0 ? null : client.ContactPersonId,
            };
        }
        else if (party.HasRole(PartyRoleKind.Client) && party.Client is null)
        {
            client = new ClientProfile(Since: today);
        }

        if (request.Partner?.AgreementFileId is { } fileId && (party.Id == 0
            || !await db.PartyFiles.AnyAsync(f => f.Id == fileId && f.PartyId == party.Id, ct)))
        {
            throw new DomainException("Скан договора загружается в файлы партнёра.");
        }

        party.SetProfiles(client, request.Partner);

        if (request.EffectiveFrom is { } from && from > today.AddYears(1))
        {
            throw new DomainException("Дата «действует с» слишком далеко в будущем.");
        }

        party.DescribeChange(request.EffectiveFrom ?? today, request.ChangeReason);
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
