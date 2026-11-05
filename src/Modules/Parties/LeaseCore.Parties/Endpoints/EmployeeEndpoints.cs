using System.Security.Claims;
using System.Text.RegularExpressions;
using FluentValidation;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.Infrastructure.Web;
using LeaseCore.Parties.Access;
using LeaseCore.Parties.Accounts;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Persistence;
using LeaseCore.Platform.Contracts;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Wolverine;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Parties.Endpoints;

/// <param name="AccountSubject">The Keycloak account; null until an administrator binds one.</param>
/// <param name="UnitSince">The first day in the current unit: the start of the latest assignment.</param>
public record EmployeeDto(
    long Id, long PartyId, string FullName, string PersonnelNumber, string? AccountSubject, string Position, long UnitId, string UnitPath,
    DateOnly HiredOn, DateOnly? DismissedOn, EmploymentContract Contract, DateOnly? ProbationUntil, string? WorkEmail, string? WorkPhone,
    string? Extension, DateOnly UnitSince)
{
    internal static EmployeeDto From(Employee e, string fullName) => new(
        e.Id, e.PartyId, fullName, e.PersonnelNumber, e.AccountSubject, e.Position, e.UnitId, e.OwnerUnitPath.ToString(), e.HiredOn, e.DismissedOn,
        e.Contract, e.ProbationUntil, e.WorkEmail, e.WorkPhone, e.Extension, e.Assignments.Max(a => a.From));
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

/// <summary>
/// A Keycloak account to create for the employee: login and e-mail. With <paramref name="SendLink"/> Keycloak mails a link to
/// set the password; <paramref name="RequireTwoFactor"/> asks for an authenticator app at the first sign-in (design A4).
/// </summary>
public sealed record NewAccountRequest(string Login, string? Email, bool SendLink = false, bool RequireTwoFactor = false);

/// <summary>
/// The employee card (design S2): personnel data and work contacts. <paramref name="UnitId"/> corrects the unit of the
/// first assignment, null keeps it; a change of unit at work is a transfer.
/// </summary>
public sealed record UpdateEmployeeRequest(
    string PersonnelNumber, string Position, DateOnly HiredOn, long? UnitId, EmploymentContract Contract = EmploymentContract.Labor,
    DateOnly? ProbationUntil = null, string? WorkEmail = null, string? WorkPhone = null, string? Extension = null);

/// <summary>Binds an existing Keycloak account (<paramref name="AccountSubject"/>) or a new one (<paramref name="NewAccount"/>); neither unbinds.</summary>
public sealed record BindAccountRequest(string? AccountSubject, NewAccountRequest? NewAccount = null);

/// <summary>The signed-in employee as the app shows it: «табельный – Фамилия И. О.», position and unit.</summary>
public sealed record CurrentEmployeeDto(string PersonnelNumber, string FullName, string ShortName, string Position, string UnitName);

/// <param name="Position">The position in the period; null in periods recorded before positions were kept.</param>
/// <param name="Order">Приказ the period started with.</param>
public sealed record AssignmentDto(long UnitId, string UnitPath, DateOnly From, DateOnly? To, string? Position, string? Order);

/// <summary>
/// Hire an existing person (<paramref name="PartyId"/>, e.g. a client or a former employee) or register a new one
/// (<paramref name="Person"/>). The design S5 hires without an account: an administrator binds one later; the API still
/// takes an existing Keycloak user (<paramref name="AccountSubject"/>) or a new one (<paramref name="NewAccount"/>).
/// </summary>
public sealed record HireEmployeeRequest(
    long? PartyId, PersonDto? Person, string PersonnelNumber, string? AccountSubject, string Position, long UnitId, DateOnly From,
    NewAccountRequest? NewAccount = null, EmploymentContract Contract = EmploymentContract.Labor, DateOnly? ProbationUntil = null,
    string? Order = null, string? WorkEmail = null, string? WorkPhone = null, string? Extension = null)
{
    internal EmploymentDetails Details => new(Contract, ProbationUntil, WorkEmail, WorkPhone, Extension);
}

/// <param name="Position">The new position, null to keep the current one.</param>
/// <param name="Order">Приказ о переводе.</param>
public sealed record TransferEmployeeRequest(long UnitId, DateOnly Date, string? Position = null, string? Order = null);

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
        RuleFor(r => r).Must(r => string.IsNullOrWhiteSpace(r.AccountSubject) || r.NewAccount is null)
            .OverridePropertyName("accountSubject")
            .WithMessage("Выберите учётную запись Keycloak или создайте новую, не обе сразу.");
        RuleFor(r => r.NewAccount!).SetValidator(new NewAccountRequestValidator()).When(r => r.NewAccount is not null);
        RuleFor(r => r.Order).MaximumLength(100);
        RuleFor(r => r.WorkEmail).EmailAddress().MaximumLength(255).When(r => !string.IsNullOrWhiteSpace(r.WorkEmail));
        RuleFor(r => r.WorkPhone).MaximumLength(50);
        RuleFor(r => r.Extension).MaximumLength(20);
    }
}

public sealed class UpdateEmployeeRequestValidator : AbstractValidator<UpdateEmployeeRequest>
{
    public UpdateEmployeeRequestValidator()
    {
        RuleFor(r => r.PersonnelNumber).NotEmpty().MaximumLength(20);
        RuleFor(r => r.Position).NotEmpty().MaximumLength(200);
        RuleFor(r => r.WorkEmail).EmailAddress().MaximumLength(255).When(r => !string.IsNullOrWhiteSpace(r.WorkEmail));
        RuleFor(r => r.WorkPhone).MaximumLength(50);
        RuleFor(r => r.Extension).MaximumLength(20);
    }
}

public sealed class BindAccountRequestValidator : AbstractValidator<BindAccountRequest>
{
    public BindAccountRequestValidator()
    {
        RuleFor(r => r.AccountSubject).MaximumLength(64);
        RuleFor(r => r).Must(r => string.IsNullOrWhiteSpace(r.AccountSubject) || r.NewAccount is null)
            .OverridePropertyName("accountSubject")
            .WithMessage("Выберите учётную запись Keycloak или создайте новую, не обе сразу.");
        RuleFor(r => r.NewAccount!).SetValidator(new NewAccountRequestValidator()).When(r => r.NewAccount is not null);
    }
}

public sealed class TransferEmployeeRequestValidator : AbstractValidator<TransferEmployeeRequest>
{
    public TransferEmployeeRequestValidator()
    {
        RuleFor(r => r.Position).MaximumLength(200);
        RuleFor(r => r.Order).MaximumLength(100);
    }
}

public sealed partial class NewAccountRequestValidator : AbstractValidator<NewAccountRequest>
{
    public NewAccountRequestValidator()
    {
        RuleFor(r => r.Login).NotEmpty().MaximumLength(100)
            .Matches(LoginPattern()).WithMessage("Логин: латиница, цифры, точка, дефис, «_» или «@», от 3 символов.");
        RuleFor(r => r.Email).EmailAddress().MaximumLength(255).When(r => !string.IsNullOrEmpty(r.Email));
        RuleFor(r => r.Email).NotEmpty().When(r => r.SendLink).WithMessage("Для письма со ссылкой укажите e-mail.");
    }

    [GeneratedRegex("^[A-Za-z0-9._@-]{3,}$")]
    private static partial Regex LoginPattern();
}

/// <summary>PER-2 employee role and ORG-2 transfers. Managed by the reference-data administrator.</summary>
[Tags("Employees")]
public static class EmployeeEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/employees")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<List<EmployeeDto>> List(PartiesDbContext db, CancellationToken ct) =>
        await (from e in db.Employees.AsNoTracking()
               join p in db.Parties on e.PartyId equals p.Id
               orderby p.DisplayName
               select new EmployeeDto(
                   e.Id, e.PartyId, p.DisplayName, e.PersonnelNumber, e.AccountSubject, e.Position, e.UnitId,
                   e.OwnerUnitPath.ToString(), e.HiredOn, e.DismissedOn, e.Contract, e.ProbationUntil, e.WorkEmail, e.WorkPhone, e.Extension,
                   e.Assignments.Max(a => a.From)))
            .ToListAsync(ct);

    [NonTransactional]
    [WolverineGet("/api/employees/{id:long}")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<Results<Ok<EmployeeDto>, NotFound>> Get(long id, PartiesDbContext db, CancellationToken ct)
    {
        var found = await (from e in db.Employees.AsNoTracking()
                           join p in db.Parties on e.PartyId equals p.Id
                           where e.Id == id
                           select new { Employee = e, p.DisplayName })
            .SingleOrDefaultAsync(ct);
        return found is null ? TypedResults.NotFound() : TypedResults.Ok(EmployeeDto.From(found.Employee, found.DisplayName));
    }

    // Any signed-in user reads their own card; accounts without an employee (the partner) get 404.
    [NonTransactional]
    [WolverineGet("/api/employees/me")]
    [Authorize(Policy = Policies.Authenticated)]
    public static async Task<Results<Ok<CurrentEmployeeDto>, NotFound>> Me(
        HttpContext http, PartiesDbContext db, CancellationToken ct)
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
    }

    [NonTransactional]
    [WolverineGet("/api/employees/{id:long}/assignments")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<Results<Ok<List<AssignmentDto>>, NotFound>> Assignments(
        long id, PartiesDbContext db, CancellationToken ct)
    {
        var employee = await db.Employees.AsNoTracking().SingleOrDefaultAsync(e => e.Id == id, ct);
        return employee is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(employee.Assignments.OrderBy(a => a.From)
                .Select(a => new AssignmentDto(a.UnitId, a.UnitPath.ToString(), a.From, a.To, a.Position, a.Order)).ToList());
    }

    // Вне ТЗ: the administrator types a login and sees whose account it is before binding it.
    [NonTransactional]
    [WolverineGet("/api/employees/accounts")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<Results<Ok<AccountDto>, NotFound>> Accounts(
        string? login, string? subject, PartiesDbContext db, IAccountDirectory accounts, CancellationToken ct)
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
    }

    // Owns its transaction: an account created in Keycloak is deleted again when the hire does not commit,
    // which the middleware's transaction could not do.
    [NonTransactional]
    [WolverinePost("/api/employees")]
    [Authorize(Policy = Policies.StructureWrite)]
    public static async Task<(Created<HiredEmployeeDto>, OutgoingMessages)> Hire(
        HireEmployeeRequest request, PartiesDbContext db, DuplicateCheck duplicates, IUserUnitDirectory directory,
        IAccountDirectory accounts, TenantUsage usage, ILogger<Employee> logger, CancellationToken ct)
    {
        var unit = await db.OrgUnits.FindAsync([request.UnitId], ct)
            ?? throw new NotFoundException($"Подразделение {request.UnitId} не найдено.");
        var subject = string.IsNullOrWhiteSpace(request.AccountSubject) ? null : request.AccountSubject.Trim();

        // The plan's limit of users counts accounts: it is checked before an account is bound or made.
        if (subject is not null || request.NewAccount is not null)
        {
            await usage.EnsureRoomAsync(QuotaResources.Users, 1, ct);
        }

        if (subject is not null)
        {
            await EnsureAccountAsync(subject, null, db, accounts, ct);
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

        if (existingParty is not null
            && await db.Employees.AsNoTracking().AnyAsync(e => e.PartyId == existingParty.Id && e.DismissedOn == null, ct))
        {
            throw new ConflictException($"«{existingParty.DisplayName}» уже работает в компании.");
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

                var account = created?.Account.Subject ?? subject;

                // A former employee comes back on the same card: the history of the earlier work stays with it.
                var employee = await db.Employees.SingleOrDefaultAsync(e => e.PartyId == party.Id, ct);
                if (employee is null)
                {
                    employee = Employee.Hire(party, request.PersonnelNumber, account, request.Position, unit, request.From, request.Details, request.Order);
                    db.Employees.Add(employee);
                }
                else
                {
                    employee.Rehire(request.PersonnelNumber, request.Position, unit, request.From, request.Details, request.Order);
                    employee.BindAccount(account);
                }

                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                return (party, employee);
            });

            OutgoingMessages sync = [];
            if (hiredEmployee.AccountSubject is { } bound)
            {
                await directory.InvalidateAsync(bound, ct);

                // ORG-17: the account becomes an employee and a member of the unit in OpenFGA.
                sync.Add(new SyncAccountAccess(bound));
            }

            return (
                TypedResults.Created(
                    $"/api/employees/{hiredEmployee.Id}",
                    new HiredEmployeeDto(EmployeeDto.From(hiredEmployee, hiredParty.DisplayName), created?.TemporaryPassword)),
                sync);
        }
        catch when (created is not null)
        {
            // The hire failed: the account made for it would be an orphan with a password nobody saw.
            await accounts.DeleteAsync(created.Account.Subject, CancellationToken.None);
            throw;
        }
    }

    // Design S2: a mistake made at hire is fixed here, not by dismissing and hiring again.
    [WolverinePut("/api/employees/{id:long}")]
    [Authorize(Policy = Policies.StructureWrite)]
    public static async Task<(Results<Ok<EmployeeDto>, NotFound>, OutgoingMessages)> Update(
        long id, UpdateEmployeeRequest request, PartiesDbContext db, IUserUnitDirectory directory, ILogger<Employee> logger, CancellationToken ct)
    {
        var employee = await db.Employees.SingleOrDefaultAsync(e => e.Id == id, ct);
        if (employee is null)
        {
            return (TypedResults.NotFound(), []);
        }

        var party = await db.Parties.SingleAsync(p => p.Id == employee.PartyId, ct);
        var firstUnitId = request.UnitId ?? employee.Assignments.Where(a => a.From >= employee.HiredOn).MinBy(a => a.From)!.UnitId;
        var firstUnit = await db.OrgUnits.FindAsync([firstUnitId], ct)
            ?? throw new NotFoundException($"Подразделение {firstUnitId} не найдено.");

        employee.Correct(
            request.PersonnelNumber, request.Position, request.HiredOn, firstUnit,
            new EmploymentDetails(request.Contract, request.ProbationUntil, request.WorkEmail, request.WorkPhone, request.Extension));
        await db.SaveChangesAsync(ct);
        PartiesLog.EmployeeCorrected(logger, employee.Id);

        // ORG-17: the unit of the first assignment may have changed.
        OutgoingMessages sync = [];
        if (employee.AccountSubject is { } subject)
        {
            await directory.InvalidateAsync(subject, ct);
            sync.Add(new SyncAccountAccess(subject));
        }

        return (TypedResults.Ok(EmployeeDto.From(employee, party.DisplayName)), sync);
    }

    // The account the employee signs in with: an existing Keycloak user, a new one, or none. Owns its save like Hire:
    // a new Keycloak account is deleted again when the binding does not commit.
    [NonTransactional]
    [WolverinePut("/api/employees/{id:long}/account")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<(Results<Ok<HiredEmployeeDto>, NotFound>, OutgoingMessages)> BindAccount(
        long id, BindAccountRequest request, PartiesDbContext db, IUserUnitDirectory directory, IAccountDirectory accounts, TenantUsage usage,
        ILogger<Employee> logger, CancellationToken ct)
    {
        var employee = await db.Employees.SingleOrDefaultAsync(e => e.Id == id, ct);
        if (employee is null)
        {
            return (TypedResults.NotFound(), []);
        }

        var party = await db.Parties.SingleAsync(p => p.Id == employee.PartyId, ct);
        var previous = employee.AccountSubject;
        var subject = string.IsNullOrWhiteSpace(request.AccountSubject) ? null : request.AccountSubject.Trim();
        if (previous is null && (subject is not null || request.NewAccount is not null))
        {
            await usage.EnsureRoomAsync(QuotaResources.Users, 1, ct);
        }

        if (subject is not null && subject != previous)
        {
            await EnsureAccountAsync(subject, employee.Id, db, accounts, ct);
        }

        var created = request.NewAccount is { } newAccount ? await CreateAccountAsync(newAccount, party.Person, accounts, logger, ct) : null;
        try
        {
            employee.BindAccount(created?.Account.Subject ?? subject);
            await db.SaveChangesAsync(ct);
        }
        catch when (created is not null)
        {
            await accounts.DeleteAsync(created.Account.Subject, CancellationToken.None);
            throw;
        }

        PartiesLog.EmployeeCorrected(logger, employee.Id);

        // ORG-17: a new account takes over the tuples of the old one, which loses them.
        OutgoingMessages sync = [];
        foreach (var account in new[] { previous, employee.AccountSubject }.OfType<string>().Distinct())
        {
            await directory.InvalidateAsync(account, ct);
            sync.Add(new SyncAccountAccess(account));
        }

        return (TypedResults.Ok(new HiredEmployeeDto(EmployeeDto.From(employee, party.DisplayName), created?.TemporaryPassword)), sync);
    }

    /// <summary>
    /// Design S7: the employee moves to another unit, maybe with a new position. Their roles in units that do not cover
    /// the new one close the same day (ORG-19): the administrator gives new ones in Администрирование.
    /// </summary>
    [WolverinePost("/api/employees/{id:long}/transfer")]
    [Authorize(Policy = Policies.StructureWrite)]
    public static async Task<(Results<Ok<EmployeeDto>, NotFound>, OutgoingMessages)> Transfer(
        long id, TransferEmployeeRequest request, PartiesDbContext db, IUserUnitDirectory directory, TimeProvider clock, ClaimsPrincipal user,
        CancellationToken ct)
    {
        var employee = await db.Employees.SingleOrDefaultAsync(e => e.Id == id, ct);
        if (employee is null)
        {
            return (TypedResults.NotFound(), []);
        }

        if (request.Date > DateOnly.FromDateTime(clock.GetLocalNow().Date))
        {
            throw new DomainException("Перевод будущей датой не поддерживается: оформите его в день перевода.");
        }

        var unit = await db.OrgUnits.FindAsync([request.UnitId], ct)
            ?? throw new NotFoundException($"Подразделение {request.UnitId} не найдено.");
        var party = await db.Parties.SingleAsync(p => p.Id == employee.PartyId, ct);

        employee.Transfer(unit, request.Date, request.Position, request.Order);
        var today = DateOnly.FromDateTime(clock.GetLocalNow().Date);
        var held = await (from a in db.AccessAssignments
                          join u in db.OrgUnits on a.UnitId equals u.Id
                          where a.EmployeeId == employee.Id && a.ClosedAt == null && (a.EndsOn == null || a.EndsOn >= today)
                          select new { Assignment = a, Path = u.Path.ToString() })
            .ToListAsync(ct);
        var path = unit.Path.ToString();
        foreach (var assignment in held.Where(h => path != h.Path && !(h.Assignment.IncludeChildren && path.StartsWith($"{h.Path}.", StringComparison.Ordinal))))
        {
            assignment.Assignment.Close(user.FindFirst("sub")?.Value, user.FindFirst("name")?.Value ?? user.Identity?.Name, clock.GetUtcNow(), today);
        }

        await db.SaveChangesAsync(ct);
        if (employee.AccountSubject is not { } subject)
        {
            return (TypedResults.Ok(EmployeeDto.From(employee, party.DisplayName)), []);
        }

        await directory.InvalidateAsync(subject, ct);

        // ORG-17: the account becomes a member of the new unit in OpenFGA and stops being one of the old.
        return (TypedResults.Ok(EmployeeDto.From(employee, party.DisplayName)), [new SyncAccountAccess(subject)]);
    }

    /// <summary>
    /// Design S8: <paramref name="request"/> is the first day the employee no longer works, at the latest tomorrow (the
    /// last working day is today). The account loses every tuple at once.
    /// </summary>
    [WolverinePost("/api/employees/{id:long}/dismiss")]
    [Authorize(Policy = Policies.StructureWrite)]
    public static async Task<(Results<Ok<EmployeeDto>, NotFound>, OutgoingMessages)> Dismiss(
        long id, DismissEmployeeRequest request, PartiesDbContext db, IUserUnitDirectory directory, TimeProvider clock,
        CancellationToken ct)
    {
        var employee = await db.Employees.SingleOrDefaultAsync(e => e.Id == id, ct);
        if (employee is null)
        {
            return (TypedResults.NotFound(), []);
        }

        if (request.Date > DateOnly.FromDateTime(clock.GetLocalNow().Date).AddDays(1))
        {
            throw new DomainException("Увольнение будущей датой не поддерживается: последний рабочий день не позже сегодняшнего.");
        }

        employee.Dismiss(request.Date);
        var headOf = await db.OrgUnits.Where(u => u.HeadEmployeeId == employee.Id).ToListAsync(ct);
        foreach (var unit in headOf)
        {
            unit.SetHead(null, request.Date);
        }

        await db.SaveChangesAsync(ct);
        var party = await db.Parties.SingleAsync(p => p.Id == employee.PartyId, ct);
        if (employee.AccountSubject is not { } subject)
        {
            return (TypedResults.Ok(EmployeeDto.From(employee, party.DisplayName)), []);
        }

        await directory.InvalidateAsync(subject, ct);

        // ORG-17: a dismissed account loses every tuple, and with them every staff permission and every unit.
        return (TypedResults.Ok(EmployeeDto.From(employee, party.DisplayName)), [new SyncAccountAccess(subject)]);
    }

    /// <summary>The account exists in Keycloak, is enabled and is not bound to another employee.</summary>
    internal static async Task EnsureAccountAsync(string subject, long? employeeId, PartiesDbContext db, IAccountDirectory accounts, CancellationToken ct)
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

        // An account of another company (or of none) becomes a member of this one, or its sign-in would be refused here.
        await accounts.JoinCompanyAsync(subject, ct);
    }

    internal static async Task<CreatedAccount> CreateAccountAsync(
        NewAccountRequest request, PersonDetails? person, IAccountDirectory accounts, ILogger<Employee> logger, CancellationToken ct)
    {
        var created = await accounts.CreateAsync(
            new NewAccount(
                request.Login.Trim(), string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim(), person?.FirstName, person?.LastName,
                RequireTwoFactor: request.RequireTwoFactor, SendLink: request.SendLink),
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
