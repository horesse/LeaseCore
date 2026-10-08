using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Tenancy;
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
/// gets its first administrator from the platform (<c>PrepareCompanyAdministrator</c>).
/// </summary>
[SystemHandler("Seeding runs outside any request, so there is no caller unit to filter by.")]
internal sealed class PartiesSeeder : IModuleSeeder
{
    public const long PartnerPartyId = 1001;

    /// <summary>The code of the root unit of every company.</summary>
    public const string HeadOffice = "hq";

    private static readonly DateOnly Opened = new(2020, 1, 1);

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
        if (!services.GetRequiredService<CurrentTenant>().Required.Demo)
        {
            if (!await db.OrgUnits.AnyAsync(ct))
            {
                var today = DateOnly.FromDateTime(services.GetRequiredService<TimeProvider>().GetLocalNow().DateTime);
                db.OrgUnits.Add(OrgUnit.CreateRoot(HeadOffice, "Головной офис", today));
                await db.SaveChangesAsync(ct);
            }

            return;
        }

        if (!await db.OrgUnits.AnyAsync(ct))
        {
            await SeedOrgTreeAsync(db, ct);
        }

        var units = await db.OrgUnits.ToDictionaryAsync(u => u.Code, ct);

        for (var i = 0; i < Employees.Length; i++)
        {
            var (subject, lastName, firstName, position, unitCode) = Employees[i];
            if (await db.Employees.IgnoreQueryFilters().AnyAsync(e => e.AccountSubject == subject, ct))
            {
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

            db.Employees.Add(Employee.Hire(party, $"{i + 1:D6}", subject, position, unit, Opened));
            await db.SaveChangesAsync(ct);
        }

        if (!await db.Parties.IgnoreQueryFilters().AnyAsync(p => p.Id == PartnerPartyId, ct))
        {
            var minsk1 = units["minsk1"];
            var partner = Party.CreateOrganization(
                new OrganizationDetails { Name = "ООО «Агент-Партнёр»", LegalForm = "ooo", HeadName = "Партнёров П. П." },
                "190000001",
                minsk1.Id,
                minsk1.Path);
            partner.AssignRole(new PartyRole(PartyRoleKind.Partner, PartnerKind.Agent));
            db.Entry(partner).Property(p => p.Id).CurrentValue = PartnerPartyId;
            db.Parties.Add(partner);
            await db.SaveChangesAsync(ct);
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
