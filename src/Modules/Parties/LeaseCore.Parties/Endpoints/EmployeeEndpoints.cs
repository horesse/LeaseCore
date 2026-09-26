using FluentValidation;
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

public sealed record EmployeeDto(
    long Id, long PartyId, string FullName, string PersonnelNumber, string AccountSubject, string Position, long UnitId, string UnitPath,
    DateOnly HiredOn, DateOnly? DismissedOn)
{
    internal static EmployeeDto From(Employee e, string fullName) => new(
        e.Id, e.PartyId, fullName, e.PersonnelNumber, e.AccountSubject, e.Position, e.UnitId, e.OwnerUnitPath.ToString(), e.HiredOn, e.DismissedOn);
}

/// <summary>The signed-in employee as the app shows it: «табельный – Фамилия И. О.», position and unit.</summary>
public sealed record CurrentEmployeeDto(string PersonnelNumber, string FullName, string ShortName, string Position, string UnitName);

public sealed record AssignmentDto(long UnitId, string UnitPath, DateOnly From, DateOnly? To);

/// <summary>Hire an existing person (<paramref name="PartyId"/>, e.g. a client) or register a new one (<paramref name="Person"/>).</summary>
public sealed record HireEmployeeRequest(long? PartyId, PersonDto? Person, string PersonnelNumber, string AccountSubject, string Position, long UnitId, DateOnly From);

public sealed record TransferEmployeeRequest(long UnitId, DateOnly Date);

public sealed record DismissEmployeeRequest(DateOnly Date);

public sealed class HireEmployeeRequestValidator : AbstractValidator<HireEmployeeRequest>
{
    public HireEmployeeRequestValidator()
    {
        RuleFor(r => r).Must(r => (r.PartyId is null) != (r.Person is null))
            .WithName("person")
            .WithMessage("Укажите либо существующее лицо, либо данные нового.");
        RuleFor(r => r.PersonnelNumber).NotEmpty().MaximumLength(20);
        RuleFor(r => r.AccountSubject).NotEmpty().MaximumLength(64);
        RuleFor(r => r.Position).NotEmpty().MaximumLength(200);
    }
}

/// <summary>PER-2 employee role and ORG-2 transfers. Managed by the reference-data administrator.</summary>
internal static class EmployeeEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/employees").WithTags("Employees");

        group.MapGet("/", async (PartiesDbContext db, CancellationToken ct) =>
                await (from e in db.Employees.AsNoTracking()
                       join p in db.Parties on e.PartyId equals p.Id
                       orderby p.DisplayName
                       select new EmployeeDto(
                           e.Id, e.PartyId, p.DisplayName, e.PersonnelNumber, e.AccountSubject, e.Position, e.UnitId,
                           e.OwnerUnitPath.ToString(), e.HiredOn, e.DismissedOn))
                    .ToListAsync(ct))
            .RequireAuthorization(Policies.Staff);

        // Any signed-in user reads their own card; accounts without an employee (the partner) get 404.
        group.MapGet("/me", async Task<Results<Ok<CurrentEmployeeDto>, NotFound>> (HttpContext http, PartiesDbContext db, CancellationToken ct) =>
            {
                var subject = http.User.FindFirst("sub")?.Value;
                var card = subject is null
                    ? null
                    : await (from e in db.Employees.AsNoTracking()
                             join p in db.Parties.AsNoTracking() on e.PartyId equals p.Id
                             join u in db.OrgUnits.AsNoTracking() on e.UnitId equals u.Id
                             where e.AccountSubject == subject
                             select new { e.PersonnelNumber, e.Position, Unit = u.Name, p.DisplayName, p.Person })
                        .SingleOrDefaultAsync(ct);

                return card is null
                    ? TypedResults.NotFound()
                    : TypedResults.Ok(new CurrentEmployeeDto(
                        card.PersonnelNumber, card.DisplayName, ShortName(card.Person, card.DisplayName), card.Position, card.Unit));
            })
            .RequireAuthorization(Policies.Authenticated);

        group.MapGet("/{id:long}/assignments", async Task<Results<Ok<List<AssignmentDto>>, NotFound>> (
                long id, PartiesDbContext db, CancellationToken ct) =>
            {
                var employee = await db.Employees.AsNoTracking().SingleOrDefaultAsync(e => e.Id == id, ct);
                return employee is null
                    ? TypedResults.NotFound()
                    : TypedResults.Ok(employee.Assignments.OrderBy(a => a.From)
                        .Select(a => new AssignmentDto(a.UnitId, a.UnitPath.ToString(), a.From, a.To)).ToList());
            })
            .RequireAuthorization(Policies.Staff);

        group.MapPost("/", async (
                HireEmployeeRequest request, PartiesDbContext db, DuplicateCheck duplicates, IUserUnitDirectory directory, CancellationToken ct) =>
            {
                var unit = await db.OrgUnits.FindAsync([request.UnitId], ct)
                    ?? throw new NotFoundException($"Подразделение {request.UnitId} не найдено.");

                // The party and the employee commit together. A retrying execution strategy replays the
                // whole block after a transient failure, so it starts from a clean change tracker.
                var (hiredParty, hiredEmployee) = await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
                {
                    db.ChangeTracker.Clear();
                    await using var transaction = await db.Database.BeginTransactionAsync(ct);
                    Party party;
                    if (request.PartyId is { } partyId)
                    {
                        // One person can hold several roles: a client or partner contact can also be hired.
                        party = await db.Parties.SingleOrDefaultAsync(p => p.Id == partyId, ct)
                            ?? throw new NotFoundException($"Лицо {partyId} не найдено.");
                    }
                    else
                    {
                        var person = request.Person!;
                        if (await duplicates.FindServingUnitAsync(null, person.DocumentType, person.DocumentNumber, null, ct) is { } servedBy)
                        {
                            throw new ConflictException(
                                $"Лицо с таким документом уже есть в подразделении «{servedBy}». Оформите приём на существующее лицо.");
                        }

                        party = Party.CreateIndividual(person.ToDomain(), unit.Id, unit.Path);
                        db.Parties.Add(party);
                        await db.SaveChangesAsync(ct);
                    }

                    var employee = Employee.Hire(party, request.PersonnelNumber, request.AccountSubject, request.Position, unit, request.From);
                    db.Employees.Add(employee);
                    await db.SaveChangesAsync(ct);
                    await transaction.CommitAsync(ct);
                    return (party, employee);
                });

                await directory.InvalidateAsync(hiredEmployee.AccountSubject, ct);
                return TypedResults.Created(
                    $"/api/employees/{hiredEmployee.Id}",
                    EmployeeDto.From(hiredEmployee, hiredParty.DisplayName));
            })
            .Validate<HireEmployeeRequest>()
            .RequireAuthorization(Policies.ReferenceAdmin);

        group.MapPost("/{id:long}/transfer", async Task<Results<Ok<EmployeeDto>, NotFound>> (
                long id, TransferEmployeeRequest request, PartiesDbContext db, IUserUnitDirectory directory, TimeProvider clock, CancellationToken ct) =>
            {
                var employee = await db.Employees.SingleOrDefaultAsync(e => e.Id == id, ct);
                if (employee is null)
                {
                    return TypedResults.NotFound();
                }

                if (request.Date > DateOnly.FromDateTime(clock.GetLocalNow().Date))
                {
                    throw new DomainException("Перевод будущей датой не поддерживается: оформите его в день перевода.");
                }

                var unit = await db.OrgUnits.FindAsync([request.UnitId], ct)
                    ?? throw new NotFoundException($"Подразделение {request.UnitId} не найдено.");
                var party = await db.Parties.SingleAsync(p => p.Id == employee.PartyId, ct);

                employee.Transfer(unit, request.Date);
                await db.SaveChangesAsync(ct);
                await directory.InvalidateAsync(employee.AccountSubject, ct);

                return TypedResults.Ok(EmployeeDto.From(employee, party.DisplayName));
            })
            .RequireAuthorization(Policies.ReferenceAdmin);

        group.MapPost("/{id:long}/dismiss", async Task<Results<Ok<EmployeeDto>, NotFound>> (
                long id, DismissEmployeeRequest request, PartiesDbContext db, IUserUnitDirectory directory, TimeProvider clock, CancellationToken ct) =>
            {
                var employee = await db.Employees.SingleOrDefaultAsync(e => e.Id == id, ct);
                if (employee is null)
                {
                    return TypedResults.NotFound();
                }

                if (request.Date > DateOnly.FromDateTime(clock.GetLocalNow().Date))
                {
                    throw new DomainException("Увольнение будущей датой не поддерживается: оформите его в день увольнения.");
                }

                employee.Dismiss(request.Date);
                await db.SaveChangesAsync(ct);
                await directory.InvalidateAsync(employee.AccountSubject, ct);

                var party = await db.Parties.SingleAsync(p => p.Id == employee.PartyId, ct);
                return TypedResults.Ok(EmployeeDto.From(employee, party.DisplayName));
            })
            .RequireAuthorization(Policies.ReferenceAdmin);
    }

    /// <summary>«Петрова И. А.»: last name and initials.</summary>
    internal static string ShortName(PersonDetails? person, string fallback) => person is null
        ? fallback
        : string.Join(' ', new[] { person.LastName, Initial(person.FirstName), Initial(person.MiddleName) }.Where(x => x.Length > 0));

    private static string Initial(string? name) => string.IsNullOrWhiteSpace(name) ? string.Empty : $"{name.Trim()[0]}.";
}
