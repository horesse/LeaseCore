using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.Parties.Access;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Persistence;
using LeaseCore.SharedKernel.Scoping;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LeaseCore.Parties.Seeding;

/// <summary>
/// The head office of every company. A demo company (<see cref="LeaseCoreTenant.Demo"/>: development and the tests) also
/// gets the org tree from the spec (Головной офис → Минский регион → Минск-1 → Отделение №3, plus Гомель) and employees for
/// the Keycloak dev users, whose subjects match the fixed user ids in deploy/keycloak. A company the platform prepares
/// gets its first administrator from the platform (<c>PrepareCompanyAdministrator</c>). Every company gets the template
/// roles of the constructor (<see cref="AccessRoleTemplates"/>); the demo employees get their assignments and the partner's
/// account its link (design A3). The roles in units and grants of a company made before the constructor become assignments.
/// </summary>
[SystemHandler("Seeding runs outside any request, so there is no caller unit to filter by.")]
public sealed class PartiesSeeder : IModuleSeeder
{
    public const long PartnerPartyId = 1001;

    /// <summary>The partner's account in deploy/keycloak (<c>agent.partner</c>).</summary>
    public const string PartnerSubject = "00000000-0000-4000-8000-000000000008";

    /// <summary>The code of the root unit of every company.</summary>
    public const string HeadOffice = "hq";

    private static readonly DateOnly Opened = new(2020, 1, 1);

    /// <summary>The demo assignments: a role, the unit (<c>null</c> for the whole company), with the units below.</summary>
    private static readonly (int Employee, string Role, string? Unit)[] Assignments =
    [
        (0, AccessRoleTemplates.AccessAdmin, null),
        (0, AccessRoleTemplates.ReferenceAdmin, null),
        (0, AccessRoleTemplates.ProductOwner, null),
        (0, AccessRoleTemplates.DealManager, null),
        (0, AccessRoleTemplates.Compliance, null),
        (0, AccessRoleTemplates.Accountant, null),
        (1, AccessRoleTemplates.ProductOwner, null),
        (2, AccessRoleTemplates.DealManager, "minsk1"),
        (3, AccessRoleTemplates.DealManager, "gomel1"),
        (4, AccessRoleTemplates.DealManager, "minsk"),
        (5, AccessRoleTemplates.Compliance, null),
        (6, AccessRoleTemplates.Accountant, null),
    ];

    private static readonly (string Subject, string LastName, string FirstName, string Position, string Unit)[] Employees =
    [
        ("00000000-0000-4000-8000-000000000001", "Администраторов", "Андрей", "Администратор НСИ", "hq"),
        ("00000000-0000-4000-8000-000000000002", "Продуктова", "Полина", "Продуктолог", "hq"),
        ("00000000-0000-4000-8000-000000000003", "Минский", "Максим", "Менеджер сделки", "minsk1"),
        ("00000000-0000-4000-8000-000000000004", "Гомельская", "Галина", "Менеджер сделки", "gomel1"),
        ("00000000-0000-4000-8000-000000000005", "Региональный", "Роман", "Руководитель региона", "minsk"),
        ("00000000-0000-4000-8000-000000000006", "Контролёва", "Кира", "Комплаенс-офицер", "hq"),
        ("00000000-0000-4000-8000-000000000007", "Счётова", "Бэлла", "Бухгалтер", "hq"),
    ];

    public int Order => 10;

    public async Task SeedAsync(IServiceProvider services, CancellationToken ct)
    {
        var db = services.GetRequiredService<PartiesDbContext>();
        var clock = services.GetRequiredService<TimeProvider>();
        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var fresh = !await db.AccessRoles.AnyAsync(ct);
        var roles = await AccessRoleTemplates.EnsureAsync(db, now, ct);
        if (!services.GetRequiredService<CurrentTenant>().Required.Demo)
        {
            if (!await db.OrgUnits.AnyAsync(ct))
            {
                db.OrgUnits.Add(OrgUnit.CreateRoot(HeadOffice, "Головной офис", today));
                await db.SaveChangesAsync(ct);
            }

            if (fresh)
            {
                await ConvertLegacyAccessAsync(db, roles, now, today, ct);
            }

            return;
        }

        if (!await db.OrgUnits.AnyAsync(ct))
        {
            await SeedOrgTreeAsync(db, ct);
        }

        var units = await db.OrgUnits.ToDictionaryAsync(u => u.Code, ct);
        var employees = new Employee[Employees.Length];
        for (var i = 0; i < Employees.Length; i++)
        {
            var (subject, lastName, firstName, position, unitCode) = Employees[i];
            if (await db.Employees.IgnoreQueryFilters().SingleOrDefaultAsync(e => e.AccountSubject == subject, ct) is { } existing)
            {
                employees[i] = existing;
                continue;
            }

            var unit = units[unitCode];
            var party = Party.CreateIndividual(
                new PersonDetails
                {
                    LastName = lastName,
                    FirstName = firstName,
                    BirthDate = new DateOnly(1985, 1, 1).AddDays(i * 97),
                    DocumentType = "passport",
                    DocumentNumber = $"MP{1_000_000 + i:D7}",
                },
                unit.Id,
                unit.Path);
            db.Parties.Add(party);
            await db.SaveChangesAsync(ct);

            employees[i] = Employee.Hire(party, $"{i + 1:D6}", subject, position, unit, Opened);
            db.Employees.Add(employees[i]);
            await db.SaveChangesAsync(ct);
        }

        foreach (var group in Assignments.GroupBy(a => a.Employee))
        {
            var employee = employees[group.Key];
            if (await db.AccessAssignments.AnyAsync(a => a.EmployeeId == employee.Id, ct))
            {
                continue;
            }

            foreach (var (_, role, unit) in group)
            {
                db.AccessAssignments.Add(AccessAssignment.Assign(
                    employee, roles[role], unit is null ? null : units[unit], includeChildren: true, Opened, null, "Демо-данные", null, "Система", now, today));
            }

            await db.SaveChangesAsync(ct);
        }

        await SeedPartnerAsync(db, units["minsk1"], now, ct);
    }

    /// <summary>The demo agent, the person who signs in for it and the link of its account (design A3).</summary>
    private static async Task SeedPartnerAsync(PartiesDbContext db, OrgUnit minsk1, DateTimeOffset now, CancellationToken ct)
    {
        var partner = await db.Parties.IgnoreQueryFilters().SingleOrDefaultAsync(p => p.Id == PartnerPartyId, ct);
        if (partner is null)
        {
            partner = Party.CreateOrganization(
                new OrganizationDetails { Name = "ООО «Агент-Партнёр»", LegalForm = "ooo", HeadName = "Партнёров П. П." },
                "190000001",
                minsk1.Id,
                minsk1.Path);
            partner.AssignRole(new PartyRole(PartyRoleKind.Partner, PartnerKind.Agent));
            db.Entry(partner).Property(p => p.Id).CurrentValue = PartnerPartyId;
            db.Parties.Add(partner);
            await db.SaveChangesAsync(ct);
        }

        if (await db.PartnerAccounts.AnyAsync(a => a.Subject == PartnerSubject, ct))
        {
            return;
        }

        var person = Party.CreateIndividual(
            new PersonDetails
            {
                LastName = "Партнёров",
                FirstName = "Пётр",
                MiddleName = "Петрович",
                BirthDate = new DateOnly(1982, 4, 12),
                DocumentType = "passport",
                DocumentNumber = "MP2000001",
            },
            minsk1.Id,
            minsk1.Path);
        db.Parties.Add(person);
        await db.SaveChangesAsync(ct);

        var employee = OrgEmployee.Hire(partner.Id, person.Id);
        employee.Update("Директор", null, null, null, "agent@demo-partner.by", [], SigningAuthority.Charter, null, null);
        db.OrgEmployees.Add(employee);
        await db.SaveChangesAsync(ct);

        db.PartnerAccounts.Add(PartnerAccount.Link(PartnerSubject, partner, employee, null, "Система", now));
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// A company made before the role constructor: its roles in units and its grants become assignments, and its earliest
    /// employee (the first administrator) administers the access and the reference data, as the realm roles let them.
    /// </summary>
    private static async Task ConvertLegacyAccessAsync(
        PartiesDbContext db, Dictionary<string, AccessRole> roles, DateTimeOffset now, DateOnly today, CancellationToken ct)
    {
        var employees = await db.Employees.IgnoreQueryFilters().Where(e => e.DismissedOn == null).ToDictionaryAsync(e => e.Id, ct);
        if (employees.Count == 0)
        {
            return;
        }

        var units = await db.OrgUnits.ToDictionaryAsync(u => u.Id, ct);
        foreach (var held in await db.EmployeeUnitRoles.Where(r => r.RevokedAt == null).ToListAsync(ct))
        {
            if (employees.GetValueOrDefault(held.EmployeeId) is { } employee && units[held.UnitId].IsActiveOn(today))
            {
                var code = held.Role switch
                {
                    UnitRoleKind.DealManager => AccessRoleTemplates.DealManager,
                    UnitRoleKind.ComplianceOfficer => AccessRoleTemplates.Compliance,
                    UnitRoleKind.Accountant => AccessRoleTemplates.Accountant,
                    _ => AccessRoleTemplates.Head,
                };
                db.AccessAssignments.Add(AccessAssignment.Assign(
                    employee, roles[code], units[held.UnitId], includeChildren: true, today, null, "Роль в подразделении до конструктора ролей",
                    held.AssignedBy, held.AssignedByName, now, today));
            }
        }

        foreach (var grant in await db.UnitAccessGrants.Where(g => g.RevokedAt == null && g.ValidTo >= today).ToListAsync(ct))
        {
            if (employees.GetValueOrDefault(grant.EmployeeId) is { } employee && units[grant.UnitId].IsActiveOn(today))
            {
                db.AccessAssignments.Add(AccessAssignment.Assign(
                    employee, roles[AccessRoleTemplates.Observer], units[grant.UnitId], includeChildren: true, today, grant.ValidTo, grant.Reason,
                    grant.GrantedBy, grant.GrantedByName, now, today));
            }
        }

        var first = employees.Values.Where(e => e.AccountSubject != null).MinBy(e => e.Id);
        if (first is not null)
        {
            Administer(db, first, roles, now, today, "Первый администратор компании");
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>The first administrator of a company: the access and the reference data of the whole company.</summary>
    public static void Administer(
        PartiesDbContext db, Employee employee, IReadOnlyDictionary<string, AccessRole> roles, DateTimeOffset now, DateOnly today, string basis)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(roles);
        foreach (var code in new[] { AccessRoleTemplates.AccessAdmin, AccessRoleTemplates.ReferenceAdmin })
        {
            if (roles.GetValueOrDefault(code) is { } role)
            {
                db.AccessAssignments.Add(AccessAssignment.Assign(employee, role, null, includeChildren: true, today, null, basis, null, "Система", now, today));
            }
        }
    }

    private static async Task SeedOrgTreeAsync(PartiesDbContext db, CancellationToken ct)
    {
        var hq = OrgUnit.CreateRoot(HeadOffice, "Головной офис", Opened);
        db.OrgUnits.Add(hq);
        await db.SaveChangesAsync(ct);

        var minsk = await AddAsync(db, hq, "minsk", "Минский регион", ct);
        var minsk1 = await AddAsync(db, minsk, "minsk1", "Филиал «Минск-1»", ct);
        await AddAsync(db, minsk1, "minsk1_d3", "Отделение №3", ct);
        var gomel = await AddAsync(db, hq, "gomel", "Гомельский регион", ct);
        await AddAsync(db, gomel, "gomel1", "Филиал «Гомель-1»", ct);
    }

    private static async Task<OrgUnit> AddAsync(PartiesDbContext db, OrgUnit parent, string code, string name, CancellationToken ct)
    {
        var unit = parent.CreateChild(code, name, Opened);
        db.OrgUnits.Add(unit);
        await db.SaveChangesAsync(ct);
        return unit;
    }
}
