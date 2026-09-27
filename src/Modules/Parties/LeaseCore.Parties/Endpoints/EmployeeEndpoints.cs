using System.Text.RegularExpressions;
using FluentValidation;
using LeaseCore.Parties.Accounts;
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
using Microsoft.Extensions.Logging;

namespace LeaseCore.Parties.Endpoints;

public record EmployeeDto(
    long Id, long PartyId, string FullName, string PersonnelNumber, string AccountSubject, string Position, long UnitId, string UnitPath,
    DateOnly HiredOn, DateOnly? DismissedOn)
{
    internal static EmployeeDto From(Employee e, string fullName) => new(
        e.Id, e.PartyId, fullName, e.PersonnelNumber, e.AccountSubject, e.Position, e.UnitId, e.OwnerUnitPath.ToString(), e.HiredOn, e.DismissedOn);
}

/// <summary>The answer to a hire: a created account's temporary password is shown to the administrator once.</summary>
public sealed record HiredEmployeeDto : EmployeeDto
{
    internal HiredEmployeeDto(EmployeeDto employee, string? temporaryPassword)
        : base(employee) => TemporaryPassword = temporaryPassword;

    public string? TemporaryPassword { get; init; }
}

/// <summary>A Keycloak account and the employee it is bound to, if any (<paramref name="BoundTo"/>: «табельный – ФИО»).</summary>
public sealed record AccountDto(string Subject, string Login, string? FullName, string? Email, bool Enabled, long? EmployeeId, string? BoundTo);

/// <summary>A Keycloak account to create for the employee (вне ТЗ): login, e-mail and realm roles.</summary>
public sealed record NewAccountRequest(string Login, string? Email, string[]? Roles);

/// <summary>Fixes the employee card (вне ТЗ). <paramref name="UnitId"/> is the unit of the first assignment, null to keep it.</summary>
public sealed record UpdateEmployeeRequest(
    string PersonnelNumber, string Position, string? AccountSubject, DateOnly HiredOn, long? UnitId, NewAccountRequest? NewAccount = null);

/// <summary>The signed-in employee as the app shows it: «табельный – Фамилия И. О.», position and unit.</summary>
public sealed record CurrentEmployeeDto(string PersonnelNumber, string FullName, string ShortName, string Position, string UnitName);

public sealed record AssignmentDto(long UnitId, string UnitPath, DateOnly From, DateOnly? To);

/// <summary>Hire an existing person (<paramref name="PartyId"/>, e.g. a client) or register a new one (<paramref name="Person"/>).</summary>
/// <remarks>The account is either an existing Keycloak user (<paramref name="AccountSubject"/>) or a new one (<paramref name="NewAccount"/>).</remarks>
public sealed record HireEmployeeRequest(
    long? PartyId, PersonDto? Person, string PersonnelNumber, string? AccountSubject, string Position, long UnitId, DateOnly From,
    NewAccountRequest? NewAccount = null);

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
        RuleFor(r => r.Position).NotEmpty().MaximumLength(200);
        RuleFor(r => r.AccountSubject).MaximumLength(64);
        RuleFor(r => r).Must(r => string.IsNullOrWhiteSpace(r.AccountSubject) != (r.NewAccount is null))
            .OverridePropertyName("accountSubject")
            .WithMessage("Выберите учётную запись Keycloak или создайте новую.");
        RuleFor(r => r.NewAccount!).SetValidator(new NewAccountRequestValidator()).When(r => r.NewAccount is not null);
    }
}

public sealed class UpdateEmployeeRequestValidator : AbstractValidator<UpdateEmployeeRequest>
{
    public UpdateEmployeeRequestValidator()
    {
        RuleFor(r => r.PersonnelNumber).NotEmpty().MaximumLength(20);
        RuleFor(r => r.Position).NotEmpty().MaximumLength(200);
        RuleFor(r => r.AccountSubject).MaximumLength(64);
        RuleFor(r => r).Must(r => string.IsNullOrWhiteSpace(r.AccountSubject) != (r.NewAccount is null))
            .OverridePropertyName("accountSubject")
            .WithMessage("Выберите учётную запись Keycloak или создайте новую.");
        RuleFor(r => r.NewAccount!).SetValidator(new NewAccountRequestValidator()).When(r => r.NewAccount is not null);
    }
}

public sealed partial class NewAccountRequestValidator : AbstractValidator<NewAccountRequest>
{
    /// <summary>Roles an administrator grants to a new account: the staff roles and <c>pii.read</c>; partners get accounts elsewhere.</summary>
    public static readonly string[] GrantableRoles = [.. Roles.Staff, Roles.PiiRead];

    public NewAccountRequestValidator()
    {
        RuleFor(r => r.Login).NotEmpty().MaximumLength(100)
            .Matches(LoginPattern()).WithMessage("Логин: латиница, цифры, точка, дефис, «_» или «@», от 3 символов.");
        RuleFor(r => r.Email).EmailAddress().MaximumLength(255).When(r => !string.IsNullOrEmpty(r.Email));
        RuleFor(r => r.Roles).Must(roles => roles is null || roles.All(GrantableRoles.Contains)).WithMessage("Можно выдать только роли сотрудников.");
    }

    [GeneratedRegex("^[A-Za-z0-9._@-]{3,}$")]
    private static partial Regex LoginPattern();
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

        // Вне ТЗ: the administrator types a login and sees whose account it is before binding it.
        group.MapGet("/accounts", async Task<Results<Ok<AccountDto>, NotFound>> (
                string? login, string? subject, PartiesDbContext db, IAccountDirectory accounts, CancellationToken ct) =>
            {
                var account = !string.IsNullOrWhiteSpace(subject) ? await accounts.FindAsync(subject.Trim(), ct)
                    : !string.IsNullOrWhiteSpace(login) ? await accounts.FindByLoginAsync(login.Trim(), ct)
                    : throw new DomainException("Укажите логин или идентификатор учётной записи.");
                if (account is null)
                {
                    return TypedResults.NotFound();
                }

                var bound = await (from e in db.Employees.AsNoTracking()
                                   join p in db.Parties.AsNoTracking() on e.PartyId equals p.Id
                                   where e.AccountSubject == account.Subject
                                   select new { e.Id, Name = e.PersonnelNumber + " – " + p.DisplayName })
                    .SingleOrDefaultAsync(ct);
                var fullName = string.Join(' ', new[] { account.LastName, account.FirstName }.Where(x => !string.IsNullOrWhiteSpace(x)));
                return TypedResults.Ok(new AccountDto(
                    account.Subject, account.Login, fullName.Length == 0 ? null : fullName, account.Email, account.Enabled, bound?.Id, bound?.Name));
            })
            .RequireAuthorization(Policies.ReferenceAdmin);

        group.MapPost("/", async (
                HireEmployeeRequest request, PartiesDbContext db, DuplicateCheck duplicates, IUserUnitDirectory directory, IAccountDirectory accounts,
                ILogger<Employee> logger, CancellationToken ct) =>
            {
                var unit = await db.OrgUnits.FindAsync([request.UnitId], ct)
                    ?? throw new NotFoundException($"Подразделение {request.UnitId} не найдено.");
                if (request.AccountSubject is { } subject)
                {
                    await EnsureAccountAsync(subject.Trim(), null, db, accounts, ct);
                }

                var existingParty = request.PartyId is { } id
                    ? await db.Parties.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, ct) ?? throw new NotFoundException($"Лицо {id} не найдено.")
                    : null;
                if (existingParty is null
                    && await duplicates.FindServingUnitAsync(null, request.Person!.DocumentType, request.Person.DocumentNumber, null, ct) is { } servedBy)
                {
                    throw new ConflictException(
                        $"Лицо с таким документом уже есть в подразделении «{servedBy}». Оформите приём на существующее лицо.");
                }

                var created = request.NewAccount is { } newAccount
                    ? await CreateAccountAsync(newAccount, existingParty?.Person ?? request.Person!.ToDomain(), accounts, logger, ct)
                    : null;
                try
                {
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
                            party = await db.Parties.SingleAsync(p => p.Id == partyId, ct);
                        }
                        else
                        {
                            party = Party.CreateIndividual(request.Person!.ToDomain(), unit.Id, unit.Path);
                            db.Parties.Add(party);
                            await db.SaveChangesAsync(ct);
                        }

                        var account = created?.Account.Subject ?? request.AccountSubject!.Trim();
                        var employee = Employee.Hire(party, request.PersonnelNumber, account, request.Position, unit, request.From);
                        db.Employees.Add(employee);
                        await db.SaveChangesAsync(ct);
                        await transaction.CommitAsync(ct);
                        return (party, employee);
                    });

                    await directory.InvalidateAsync(hiredEmployee.AccountSubject, ct);
                    return TypedResults.Created(
                        $"/api/employees/{hiredEmployee.Id}",
                        new HiredEmployeeDto(EmployeeDto.From(hiredEmployee, hiredParty.DisplayName), created?.TemporaryPassword));
                }
                catch when (created is not null)
                {
                    // The hire failed: the account made for it would be an orphan with a password nobody saw.
                    await accounts.DeleteAsync(created.Account.Subject, CancellationToken.None);
                    throw;
                }
            })
            .Validate<HireEmployeeRequest>()
            .RequireAuthorization(Policies.ReferenceAdmin);

        // Вне ТЗ: a mistake made at hire is fixed here, not by dismissing and hiring again.
        group.MapPut("/{id:long}", async Task<Results<Ok<HiredEmployeeDto>, NotFound>> (
                long id, UpdateEmployeeRequest request, PartiesDbContext db, IUserUnitDirectory directory, IAccountDirectory accounts,
                ILogger<Employee> logger, CancellationToken ct) =>
            {
                var employee = await db.Employees.SingleOrDefaultAsync(e => e.Id == id, ct);
                if (employee is null)
                {
                    return TypedResults.NotFound();
                }

                var party = await db.Parties.SingleAsync(p => p.Id == employee.PartyId, ct);
                var firstUnitId = request.UnitId ?? employee.Assignments.MinBy(a => a.From)!.UnitId;
                var firstUnit = await db.OrgUnits.FindAsync([firstUnitId], ct)
                    ?? throw new NotFoundException($"Подразделение {firstUnitId} не найдено.");
                var previous = employee.AccountSubject;
                var subject = request.AccountSubject?.Trim();
                if (subject is not null && subject != previous)
                {
                    await EnsureAccountAsync(subject, employee.Id, db, accounts, ct);
                }

                var created = request.NewAccount is { } newAccount ? await CreateAccountAsync(newAccount, party.Person, accounts, logger, ct) : null;
                try
                {
                    employee.Correct(request.PersonnelNumber, request.Position, created?.Account.Subject ?? subject!, request.HiredOn, firstUnit);
                    await db.SaveChangesAsync(ct);
                }
                catch when (created is not null)
                {
                    await accounts.DeleteAsync(created.Account.Subject, CancellationToken.None);
                    throw;
                }

                PartiesLog.EmployeeCorrected(logger, employee.Id);
                await directory.InvalidateAsync(previous, ct);
                await directory.InvalidateAsync(employee.AccountSubject, ct);
                return TypedResults.Ok(new HiredEmployeeDto(EmployeeDto.From(employee, party.DisplayName), created?.TemporaryPassword));
            })
            .Validate<UpdateEmployeeRequest>()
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

    /// <summary>The account exists in Keycloak, is enabled and is not bound to another employee.</summary>
    private static async Task EnsureAccountAsync(string subject, long? employeeId, PartiesDbContext db, IAccountDirectory accounts, CancellationToken ct)
    {
        var account = await accounts.FindAsync(subject, ct)
            ?? throw new DomainException("Учётная запись не найдена в Keycloak: выберите существующую или создайте новую.");
        if (!account.Enabled)
        {
            throw new DomainException($"Учётная запись «{account.Login}» отключена в Keycloak.");
        }

        if (await db.Employees.AnyAsync(e => e.AccountSubject == subject && e.Id != employeeId, ct))
        {
            throw new ConflictException($"Учётная запись «{account.Login}» уже привязана к другому сотруднику.");
        }
    }

    private static async Task<CreatedAccount> CreateAccountAsync(
        NewAccountRequest request, PersonDetails? person, IAccountDirectory accounts, ILogger<Employee> logger, CancellationToken ct)
    {
        var created = await accounts.CreateAsync(
            new NewAccount(request.Login.Trim(), string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim(), person?.FirstName, person?.LastName, request.Roles ?? []),
            ct);
        PartiesLog.AccountCreated(logger, created.Account.Subject);
        return created;
    }

    /// <summary>«Петрова И. А.»: last name and initials.</summary>
    internal static string ShortName(PersonDetails? person, string fallback) => person is null
        ? fallback
        : string.Join(' ', new[] { person.LastName, Initial(person.FirstName), Initial(person.MiddleName) }.Where(x => x.Length > 0));

    private static string Initial(string? name) => string.IsNullOrWhiteSpace(name) ? string.Empty : $"{name.Trim()[0]}.";
}
