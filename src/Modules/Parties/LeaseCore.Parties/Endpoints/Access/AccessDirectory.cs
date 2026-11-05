using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Persistence;
using LeaseCore.SharedKernel.Scoping;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Parties.Endpoints.Access;

/// <summary>An employee as the administration shows them: «Петрова И. А.», the number and the unit.</summary>
internal sealed record EmployeeName(long Id, string? Subject, string ShortName, string FullName, string PersonnelNumber, long UnitId, DateOnly? DismissedOn);

/// <summary>
/// Design A1–A9: the administration of access looks at every employee and unit of the company, whatever the
/// administrator's own units are: an administrator of access holds no reading permission of the records.
/// </summary>
[SystemHandler("The access administration manages the accounts and roles of every employee of the company.")]
internal static class AccessDirectory
{
    public static IQueryable<Employee> Employees(PartiesDbContext db) => db.Employees.IgnoreQueryFilters().AsNoTracking();

    /// <summary>Every employee, tracked: the access administration binds and unbinds accounts.</summary>
    public static IQueryable<Employee> TrackedEmployees(PartiesDbContext db) => db.Employees.IgnoreQueryFilters();

    public static IQueryable<Party> Parties(PartiesDbContext db) => db.Parties.IgnoreQueryFilters().AsNoTracking();

    /// <summary>The assignments in force on <paramref name="today"/>.</summary>
    public static IQueryable<AccessAssignment> ActiveAssignments(PartiesDbContext db, DateOnly today) =>
        db.AccessAssignments.AsNoTracking().Where(a => a.ClosedAt == null && a.StartsOn <= today && (a.EndsOn == null || a.EndsOn >= today));

    /// <summary>The names of <paramref name="ids"/>, or of every employee when <c>null</c>.</summary>
    public static async Task<Dictionary<long, EmployeeName>> NamesAsync(PartiesDbContext db, IEnumerable<long>? ids, CancellationToken ct)
    {
        var wanted = ids?.Distinct().ToList();
        var rows = await (from e in Employees(db)
                          join p in Parties(db) on e.PartyId equals p.Id
                          where wanted == null || wanted.Contains(e.Id)
                          select new { e.Id, e.AccountSubject, p.Person, p.DisplayName, e.PersonnelNumber, e.UnitId, e.DismissedOn })
            .ToListAsync(ct);
        return rows.ToDictionary(
            r => r.Id,
            r => new EmployeeName(
                r.Id, r.AccountSubject, EmployeeEndpoints.ShortName(r.Person, r.DisplayName), r.DisplayName, r.PersonnelNumber, r.UnitId, r.DismissedOn));
    }

    /// <summary>Where an assignment holds, as the lists say it: «Минский филиал, с дочерними», «Вся компания».</summary>
    public static string Where(long? unitId, bool includeChildren, IReadOnlyDictionary<long, OrgUnit> units) =>
        unitId is { } id && units.GetValueOrDefault(id) is { } unit
            ? includeChildren && units.Values.Any(u => u.ParentId == id) ? $"{unit.Name}, с дочерними" : unit.Name
            : unitId is null ? "Вся компания" : "—";
}
