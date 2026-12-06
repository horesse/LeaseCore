using System.Globalization;
using FluentValidation;
using LeaseCore.Infrastructure.Auditing;
using LeaseCore.Infrastructure.Authorization;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Parties.Access;
using LeaseCore.Parties.Accounts;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Persistence;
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

namespace LeaseCore.Parties.Endpoints.Access;

public enum AccountKind
{
    Employee,
    Partner,
}

public enum AccountStatus
{
    Active,
    Blocked,

    /// <summary>Never signed in.</summary>
    New,
}

/// <summary>ORG-20: what the administrator may do with an account.</summary>
public enum UserAccountAction
{
    ResetPassword,
    EndSessions,
    Block,
    Unblock,
    Link,
    Unlink,
    EditLogin,
    AssignRole,
}

/// <summary>Design A1: an account in the list.</summary>
/// <param name="PartyName">The person or the partner it is linked to; <c>null</c> when it is linked to nobody.</param>
/// <param name="PartyDetails">«00123 · Минский филиал», «Агент · представитель Ковалёва Н. С.».</param>
public sealed record AccountRow(
    string Subject, string Login, string? Email, AccountKind Kind, long? PartyId, long? EmployeeId, string? PartyName, string? PartyDetails,
    long? UnitId, AccountStatus Status, bool TwoFactor, DateTimeOffset? LastSignIn);

public sealed record AccountCounts(int All, int Employees, int Partners);

public sealed record AccountPage(IReadOnlyList<AccountRow> Items, int Total, int Page, int PageSize, AccountCounts Counts);

/// <summary>Design A2: whom the account is linked to.</summary>
/// <param name="Details">«00123 · Менеджер по сделкам · Минский филиал › Отдел продаж», «сотрудник ООО «…», директор».</param>
public sealed record AccountPersonDto(
    long PartyId, string Name, PartyKind PartyKind, IReadOnlyList<PartyRoleKind> Roles, string? Details, long? EmployeeId, long? OrgEmployeeId,
    long? PartnerId, string? PartnerName);

/// <summary>Design A2: a Keycloak session with the browser it started in, as the sign-in recorded it.</summary>
public sealed record AccountSessionDto(string Id, string Browser, string? IpAddress, DateTimeOffset Started, DateTimeOffset LastAccess);

/// <summary>Design A2: one line of the account's journal.</summary>
public sealed record AccountJournalLine(DateTimeOffset At, string Text);

/// <summary>Design A2: an account with its person, sign-in data, sessions and journal.</summary>
public sealed record AccountCardDto(
    string Subject, string Login, string? Email, bool EmailVerified, AccountKind Kind, AccountStatus Status, DateTimeOffset? CreatedAt,
    string? CreatedByName, AccountPersonDto? Person, bool TwoFactor, bool TwoFactorRequired, DateTimeOffset? PasswordChangedAt,
    DateTimeOffset? LastSignIn, IReadOnlyList<AccountSessionDto> Sessions, IReadOnlyList<AccountJournalLine> Journal,
    IReadOnlyList<UserAccountAction> Actions, bool Federated);

/// <summary>Design A4: an employee without an account.</summary>
/// <param name="Details">«Менеджер по сделкам · Минский филиал › Отдел продаж · принята 12.10.2026».</param>
public sealed record AccountlessEmployeeDto(long EmployeeId, string FullName, string PersonnelNumber, string Details, string? WorkEmail, string UnitName);

/// <summary>Design A3: an employee of a partner organization who may sign in for it.</summary>
public sealed record PartnerPersonDto(long OrgEmployeeId, string Name, string? Position, string? WorkEmail);

/// <summary>Design A3: a partner to link a partner's account with.</summary>
/// <param name="DomainMatches">The account's e-mail is of the partner's domain.</param>
public sealed record PartnerCandidateDto(
    long PartyId, string Name, PartyKind PartyKind, string? Unp, PartnerKind? PartnerKind, bool DomainMatches, IReadOnlyList<PartnerPersonDto> People);

/// <summary>
/// Design A3: whom the account is linked to: an employee of the company, or a partner and who of it signs in (an employee
/// of a partner organization, or the partner itself when it is an entrepreneur or an individual).
/// </summary>
public sealed record LinkAccountRequest(AccountKind Kind, long? EmployeeId, long? PartnerId, long? OrgEmployeeId);

/// <summary>Design A4: a new account for an employee or a partner, with a link to set the password or a temporary one.</summary>
public sealed record CreateAccountRequest(
    AccountKind Kind, string Login, string? Email, bool SendLink, bool RequireTwoFactor, long? EmployeeId, long? PartnerId, long? OrgEmployeeId);

/// <param name="TemporaryPassword">Shown once; <c>null</c> when Keycloak mailed a link.</param>
public sealed record CreatedAccountDto(string Subject, string? TemporaryPassword);

public sealed record ResetPasswordRequest(bool SendLink);

public sealed record ResetPasswordDto(string? TemporaryPassword);

/// <param name="SessionId">One session; <c>null</c> for all of them.</param>
public sealed record EndSessionsRequest(string? SessionId);

public sealed record ChangeLoginRequest(string? Email, bool RequireTwoFactor);

/// <summary>The panel of the administration (design AdmSide): what needs attention and how many of each.</summary>
public sealed record AdminSummaryDto(
    int EmployeesWithoutAccount, int AccountsWithoutParty, int Blocked, int PendingRequests, int ExpiringAssignments, int Accounts, int Roles,
    int Assignments);

public sealed class CreateAccountRequestValidator : AbstractValidator<CreateAccountRequest>
{
    public CreateAccountRequestValidator()
    {
        RuleFor(r => r.Login).NotEmpty().MaximumLength(100)
            .Matches("^[A-Za-z0-9._@-]{3,}$").WithMessage("Логин: латиница, цифры, точка, дефис, «_» или «@», от 3 символов.");
        RuleFor(r => r.Email).EmailAddress().MaximumLength(255).When(r => !string.IsNullOrEmpty(r.Email));
        RuleFor(r => r.Email).NotEmpty().When(r => r.SendLink).WithMessage("Для письма со ссылкой укажите e-mail.");
        RuleFor(r => r.EmployeeId).NotNull().When(r => r.Kind == AccountKind.Employee).WithMessage("Выберите сотрудника.");
        RuleFor(r => r.PartnerId).NotNull().When(r => r.Kind == AccountKind.Partner).WithMessage("Выберите партнёра.");
    }
}

public sealed class ChangeLoginRequestValidator : AbstractValidator<ChangeLoginRequest>
{
    public ChangeLoginRequestValidator() => RuleFor(r => r.Email).NotEmpty().EmailAddress().MaximumLength(255).When(r => r.Email is not null);
}

/// <summary>
/// Design A1–A4: the accounts of the company in Keycloak (the members of its organization) and whom each is linked to.
/// Keycloak keeps the passwords, second factors and sessions; the journal keeps every action of the administrator and
/// every sign-in (<see cref="AccountJournal"/>).
/// </summary>
[Tags("Access")]
public static class AccountAdminEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/access/summary")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<AdminSummaryDto> Summary(
        PartiesDbContext db, IAccountDirectory directory, TimeProvider clock, CancellationToken ct)
    {
        var today = AccessAssignmentEndpoints.Today(clock);
        var members = await directory.MembersAsync(ct);
        var links = await LinksAsync(db, ct);
        var soon = today.AddDays(AccessAssignmentEndpoints.ExpiringDays);
        var open = db.AccessAssignments.AsNoTracking().Where(a => a.ClosedAt == null && (a.EndsOn == null || a.EndsOn >= today));
        return new AdminSummaryDto(
            await AccessDirectory.Employees(db).CountAsync(e => e.DismissedOn == null && e.AccountSubject == null, ct),
            members.Count(m => !links.Employees.ContainsKey(m.Subject) && !links.Partners.ContainsKey(m.Subject)),
            members.Count(m => !m.Enabled),
            await db.UnitAccessRequests.CountAsync(r => r.State == UnitAccessRequestState.Pending, ct),
            await open.CountAsync(a => a.StartsOn <= today && a.EndsOn != null && a.EndsOn <= soon, ct),
            members.Count,
            await db.AccessRoles.CountAsync(r => r.DeletedAt == null, ct),
            await open.CountAsync(ct));
    }

    [NonTransactional]
    [WolverineGet("/api/access/accounts")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<AccountPage> List(
        AccountKind? kind, string? search, AccountStatus? status, bool? linked, long? unitId, int? page, int? pageSize, PartiesDbContext db,
        IAccountDirectory directory, AccountJournal journal, CancellationToken ct)
    {
        var rows = await RowsAsync(db, directory, journal, ct);
        var counts = new AccountCounts(rows.Count, rows.Count(r => r.Kind == AccountKind.Employee), rows.Count(r => r.Kind == AccountKind.Partner));
        IEnumerable<AccountRow> query = rows;
        if (kind is { } k)
        {
            query = query.Where(r => r.Kind == k);
        }

        if (status is { } s)
        {
            query = query.Where(r => r.Status == s);
        }

        if (linked is { } l)
        {
            query = query.Where(r => (r.PartyId is not null) == l);
        }

        if (unitId is { } unit)
        {
            query = query.Where(r => r.UnitId == unit);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var text = search.Trim();
            query = query.Where(r => new[] { r.Login, r.Email, r.PartyName, r.PartyDetails }.Any(v => v?.Contains(text, StringComparison.CurrentCultureIgnoreCase) == true));
        }

        var filtered = query.ToList();
        var number = Math.Max(page ?? 1, 1);
        var size = Math.Clamp(pageSize ?? 12, 1, 200);
        return new AccountPage([.. filtered.Skip((number - 1) * size).Take(size)], filtered.Count, number, size, counts);
    }

    [NonTransactional]
    [WolverineGet("/api/access/accounts/{subject}")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<Results<Ok<AccountCardDto>, NotFound>> Get(
        string subject, PartiesDbContext db, IAccountDirectory directory, AuditDbContext audit, CancellationToken ct)
    {
        var account = await MemberAsync(directory, subject, ct);
        return account is null ? TypedResults.NotFound() : TypedResults.Ok(await DetailsAsync(account, db, directory, audit, ct));
    }

    [NonTransactional]
    [WolverineGet("/api/access/accountless-employees")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<IReadOnlyList<AccountlessEmployeeDto>> AccountlessEmployees(PartiesDbContext db, CancellationToken ct)
    {
        var employees = await AccessDirectory.Employees(db).Where(e => e.DismissedOn == null && e.AccountSubject == null).OrderByDescending(e => e.HiredOn).ToListAsync(ct);
        var names = await AccessDirectory.NamesAsync(db, employees.Select(e => e.Id), ct);
        var units = await db.OrgUnits.AsNoTracking().ToDictionaryAsync(u => u.Id, ct);
        return [.. employees.Select(e => new AccountlessEmployeeDto(
            e.Id, names[e.Id].FullName, e.PersonnelNumber,
            $"{e.Position} · {UnitTrail(units, e.UnitId)} · с {e.HiredOn.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)}", e.WorkEmail,
            units.GetValueOrDefault(e.UnitId)?.Name ?? string.Empty))];
    }

    [NonTransactional]
    [WolverineGet("/api/access/partner-candidates")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<IReadOnlyList<PartnerCandidateDto>> PartnerCandidates(string? search, string? email, PartiesDbContext db, CancellationToken ct)
    {
        var partners = (await AccessDirectory.Parties(db).ToListAsync(ct)).Where(p => p.HasRole(PartyRoleKind.Partner));
        if (!string.IsNullOrWhiteSpace(search))
        {
            var text = search.Trim();
            partners = partners.Where(p => p.DisplayName.Contains(text, StringComparison.CurrentCultureIgnoreCase) || p.Unp?.Contains(text, StringComparison.Ordinal) == true);
        }

        var list = partners.Take(20).ToList();
        var ids = list.Select(p => p.Id).ToList();
        var people = await (from e in db.OrgEmployees.AsNoTracking()
                            join p in AccessDirectory.Parties(db) on e.PersonId equals p.Id
                            where ids.Contains(e.OrganizationId) && e.LeftOn == null
                            select new { e.Id, e.OrganizationId, p.DisplayName, e.Position, e.WorkEmail })
            .ToListAsync(ct);
        var domain = email?.Split('@') is [_, var d] ? d : null;
        return [.. list.Select(p =>
        {
            var staff = people.Where(e => e.OrganizationId == p.Id).ToList();
            return new PartnerCandidateDto(
                p.Id, p.DisplayName, p.Kind, p.Unp, p.Roles.FirstOrDefault(r => r.Kind == PartyRoleKind.Partner)?.PartnerKind,
                domain is not null && staff.Any(e => e.WorkEmail?.EndsWith("@" + domain, StringComparison.OrdinalIgnoreCase) == true),
                [.. staff.Select(e => new PartnerPersonDto(e.Id, e.DisplayName, e.Position, e.WorkEmail))]);
        }).OrderByDescending(c => c.DomainMatches)];
    }

    // Owns its transaction: an account created in Keycloak is deleted again when the link does not commit.
    [NonTransactional]
    [WolverinePost("/api/access/accounts")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<(Created<CreatedAccountDto>, OutgoingMessages)> Create(
        CreateAccountRequest request, PartiesDbContext db, IAccountDirectory directory, IUserUnitDirectory units, AccountJournal journal,
        HttpContext http, TimeProvider clock, ILogger<Employee> logger, CancellationToken ct)
    {
        Employee? employee = null;
        Party? person = null;
        if (request.Kind == AccountKind.Employee)
        {
            employee = await AccessDirectory.TrackedEmployees(db).SingleOrDefaultAsync(e => e.Id == request.EmployeeId, ct)
                ?? throw new NotFoundException($"Сотрудник {request.EmployeeId} не найден.");
            if (employee.AccountSubject is not null)
            {
                throw new ConflictException("У сотрудника уже есть учётная запись.");
            }

            person = await AccessDirectory.Parties(db).SingleAsync(p => p.Id == employee.PartyId, ct);
        }

        var (partner, orgEmployee, signer) = request.Kind == AccountKind.Partner
            ? await PartnerAsync(db, request.PartnerId, request.OrgEmployeeId, ct)
            : (null, null, null);
        var names = (person ?? signer)?.Person;
        var created = await directory.CreateAsync(
            new NewAccount(
                request.Login.Trim(), string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim(), names?.FirstName, names?.LastName,
                Partner: request.Kind == AccountKind.Partner, RequireTwoFactor: request.RequireTwoFactor, SendLink: request.SendLink),
            ct);
        var subject = created.Account.Subject;
        try
        {
            if (employee is not null)
            {
                employee.BindAccount(subject);
            }
            else
            {
                db.PartnerAccounts.Add(PartnerAccount.Link(subject, partner!, orgEmployee, AccessRoleEndpoints.Subject(http), AccessRoleEndpoints.Name(http), clock.GetUtcNow()));
            }

            await db.SaveChangesAsync(ct);
        }
        catch
        {
            await directory.DeleteAsync(subject, CancellationToken.None);
            throw;
        }

        PartiesLog.AccountCreated(logger, subject);
        await journal.RecordAsync(AccountJournal.AccountAction, subject, [Change("Создана", (person ?? signer ?? partner)?.DisplayName), Change(AccountJournal.LoginField, created.Account.Login)], ct);
        await units.InvalidateAsync(subject, ct);
        return (TypedResults.Created($"/api/access/accounts/{subject}", new CreatedAccountDto(subject, created.TemporaryPassword)), [new SyncAccountAccess(subject)]);
    }

    [Transactional(typeof(PartiesDbContext))]
    [WolverinePut("/api/access/accounts/{subject}/link")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<(Results<Ok<AccountCardDto>, NotFound>, OutgoingMessages)> Link(
        string subject, LinkAccountRequest request, PartiesDbContext db, IAccountDirectory directory, AuditDbContext audit, IUserUnitDirectory units,
        AccountJournal journal, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        var account = await MemberAsync(directory, subject, ct);
        if (account is null)
        {
            return (TypedResults.NotFound(), []);
        }

        OutgoingMessages sync = [new SyncAccountAccess(subject)];
        string? linkedTo;
        if (request.Kind == AccountKind.Employee)
        {
            if (account.Partner)
            {
                throw new DomainException("Это партнёрская учётная запись: её связывают с партнёром.");
            }

            var employee = await AccessDirectory.TrackedEmployees(db).SingleOrDefaultAsync(e => e.Id == request.EmployeeId, ct)
                ?? throw new NotFoundException($"Сотрудник {request.EmployeeId} не найден.");
            if (employee.AccountSubject is { } other && other != subject)
            {
                throw new ConflictException("У сотрудника уже есть другая учётная запись: сначала отвяжите её.");
            }

            var previous = await AccessDirectory.TrackedEmployees(db).SingleOrDefaultAsync(e => e.AccountSubject == subject && e.Id != employee.Id, ct);
            previous?.BindAccount(null);
            employee.BindAccount(subject);
            linkedTo = (await AccessDirectory.NamesAsync(db, [employee.Id], ct))[employee.Id].FullName;
        }
        else
        {
            if (!account.Partner)
            {
                throw new DomainException("Это учётная запись сотрудника: с партнёром связывают партнёрскую. Создайте отдельную учётную запись для партнёра.");
            }

            var (partner, orgEmployee, signer) = await PartnerAsync(db, request.PartnerId, request.OrgEmployeeId, ct);
            var link = await db.PartnerAccounts.SingleOrDefaultAsync(a => a.Subject == subject, ct);
            if (link is null)
            {
                db.PartnerAccounts.Add(PartnerAccount.Link(subject, partner, orgEmployee, AccessRoleEndpoints.Subject(http), AccessRoleEndpoints.Name(http), clock.GetUtcNow()));
            }
            else
            {
                link.Relink(partner, orgEmployee, AccessRoleEndpoints.Subject(http), AccessRoleEndpoints.Name(http), clock.GetUtcNow());
            }

            linkedTo = signer is null ? partner.DisplayName : $"{partner.DisplayName}, {signer.DisplayName}";
        }

        await db.SaveChangesAsync(ct);
        await journal.RecordAsync(AccountJournal.AccountAction, subject, [Change("Связана с лицом", linkedTo), Change(AccountJournal.LoginField, account.Login)], ct);
        await units.InvalidateAsync(subject, ct);
        return (TypedResults.Ok(await DetailsAsync(account, db, directory, audit, ct)), sync);
    }

    [Transactional(typeof(PartiesDbContext))]
    [WolverineDelete("/api/access/accounts/{subject}/link")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<(Results<Ok<AccountCardDto>, NotFound>, OutgoingMessages)> Unlink(
        string subject, PartiesDbContext db, IAccountDirectory directory, AuditDbContext audit, IUserUnitDirectory units, AccountJournal journal,
        CancellationToken ct)
    {
        var account = await MemberAsync(directory, subject, ct);
        if (account is null)
        {
            return (TypedResults.NotFound(), []);
        }

        if (await AccessDirectory.TrackedEmployees(db).SingleOrDefaultAsync(e => e.AccountSubject == subject, ct) is { } employee)
        {
            employee.BindAccount(null);
        }

        if (await db.PartnerAccounts.SingleOrDefaultAsync(a => a.Subject == subject, ct) is { } link)
        {
            db.PartnerAccounts.Remove(link);
        }

        await db.SaveChangesAsync(ct);
        await journal.RecordAsync(AccountJournal.AccountAction, subject, [Change("Отвязана от лица", null), Change(AccountJournal.LoginField, account.Login)], ct);
        await units.InvalidateAsync(subject, ct);
        return (TypedResults.Ok(await DetailsAsync(account, db, directory, audit, ct)), [new SyncAccountAccess(subject)]);
    }

    [Transactional(typeof(PartiesDbContext))]
    [WolverinePost("/api/access/accounts/{subject}/block")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static Task<Results<Ok<AccountCardDto>, NotFound>> Block(
        string subject, PartiesDbContext db, IAccountDirectory directory, AuditDbContext audit, AccountJournal journal, HttpContext http,
        ILoggerFactory loggers, CancellationToken ct) =>
        ActAsync(subject, db, directory, audit, journal, http, loggers, "Заблокирована", async () =>
        {
            if (subject == AccessRoleEndpoints.Subject(http))
            {
                throw new DomainException("Свою учётную запись заблокировать нельзя.");
            }

            await directory.SetEnabledAsync(subject, false, ct);
            await directory.LogoutAsync(subject, null, ct);
            return null;
        }, ct);

    [Transactional(typeof(PartiesDbContext))]
    [WolverinePost("/api/access/accounts/{subject}/unblock")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static Task<Results<Ok<AccountCardDto>, NotFound>> Unblock(
        string subject, PartiesDbContext db, IAccountDirectory directory, AuditDbContext audit, AccountJournal journal, HttpContext http,
        ILoggerFactory loggers, CancellationToken ct) =>
        ActAsync(subject, db, directory, audit, journal, http, loggers, "Разблокирована", async () =>
        {
            await directory.SetEnabledAsync(subject, true, ct);
            return null;
        }, ct);

    [Transactional(typeof(PartiesDbContext))]
    [WolverinePost("/api/access/accounts/{subject}/logout")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static Task<Results<Ok<AccountCardDto>, NotFound>> EndSessions(
        string subject, EndSessionsRequest request, PartiesDbContext db, IAccountDirectory directory, AuditDbContext audit, AccountJournal journal,
        HttpContext http, ILoggerFactory loggers, CancellationToken ct) =>
        ActAsync(subject, db, directory, audit, journal, http, loggers, request.SessionId is null ? "Сеансы завершены" : "Сеанс завершён", async () =>
        {
            await directory.LogoutAsync(subject, request.SessionId, ct);
            return null;
        }, ct);

    [Transactional(typeof(PartiesDbContext))]
    [WolverinePut("/api/access/accounts/{subject}/login")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static Task<Results<Ok<AccountCardDto>, NotFound>> ChangeLogin(
        string subject, ChangeLoginRequest request, PartiesDbContext db, IAccountDirectory directory, AuditDbContext audit, AccountJournal journal,
        HttpContext http, ILoggerFactory loggers, CancellationToken ct) =>
        ActAsync(subject, db, directory, audit, journal, http, loggers, "Вход изменён", async () =>
        {
            var account = await directory.FindAsync(subject, ct);
            if (account is { Federated: false })
            {
                var email = request.Email?.Trim() ?? throw new DomainException("Укажите рабочую почту.");
                if (!string.Equals(account.Email, email, StringComparison.OrdinalIgnoreCase))
                {
                    await directory.ChangeEmailAsync(subject, email, ct);
                }
            }

            await directory.RequireTwoFactorAsync(subject, request.RequireTwoFactor, ct);
            return account is { Federated: true }
                ? (request.RequireTwoFactor ? "Запрошена настройка 2FA" : "Запрос настройки 2FA снят")
                : $"{request.Email?.Trim()}{(request.RequireTwoFactor ? ", двухфакторный вход обязателен" : string.Empty)}";
        }, ct);

    [WolverinePost("/api/access/accounts/{subject}/reset-password")]
    [Authorize(Policy = Policies.AccessAdmin)]
    public static async Task<Results<Ok<ResetPasswordDto>, NotFound>> ResetPassword(
        string subject, ResetPasswordRequest request, IAccountDirectory directory, AccountJournal journal, HttpContext http, ILoggerFactory loggers,
        CancellationToken ct)
    {
        if (await MemberAsync(directory, subject, ct) is not { } member)
        {
            return TypedResults.NotFound();
        }

        if (member.Federated)
        {
            throw new ConflictException("Пароль доменной учётной записи меняется в корпоративном каталоге.");
        }

        var password = await directory.ResetPasswordAsync(subject, request.SendLink, ct);
        await journal.RecordAsync(
            AccountJournal.AccountAction, subject, [Change("Пароль сброшен", request.SendLink ? "письмо со ссылкой" : "временный пароль"), Change(AccountJournal.LoginField, member.Login)], ct);
        SecurityLog(loggers, http, subject, "password reset");
        return TypedResults.Ok(new ResetPasswordDto(password));
    }

    private static async Task<Results<Ok<AccountCardDto>, NotFound>> ActAsync(
        string subject, PartiesDbContext db, IAccountDirectory directory, AuditDbContext audit, AccountJournal journal, HttpContext http,
        ILoggerFactory loggers, string action, Func<Task<string?>> act, CancellationToken ct)
    {
        if (await MemberAsync(directory, subject, ct) is not { } before)
        {
            return TypedResults.NotFound();
        }

        var detail = await act();
        await journal.RecordAsync(AccountJournal.AccountAction, subject, [Change(action, detail), Change(AccountJournal.LoginField, before.Login)], ct);
        SecurityLog(loggers, http, subject, action);
        var account = await MemberAsync(directory, subject, ct) ?? throw new NotFoundException("Учётная запись не найдена в Keycloak.");
        return TypedResults.Ok(await DetailsAsync(account, db, directory, audit, ct));
    }

    private static void SecurityLog(ILoggerFactory loggers, HttpContext http, string subject, string action) =>
        Infrastructure.Security.SecurityLog.AccountAdministered(
            loggers.CreateLogger(Infrastructure.Security.SecurityLog.Category), AccessRoleEndpoints.Subject(http), subject, action);

    private static AuditChange Change(string field, string? value) => new(field, null, value);

    /// <summary>The account, if it is a member of the company's organization: the administrator manages no other.</summary>
    private static async Task<Account?> MemberAsync(IAccountDirectory directory, string subject, CancellationToken ct) =>
        (await directory.MembersAsync(ct)).FirstOrDefault(m => m.Subject == subject);

    private static async Task<(Party Partner, OrgEmployee? Employee, Party? Signer)> PartnerAsync(
        PartiesDbContext db, long? partnerId, long? orgEmployeeId, CancellationToken ct)
    {
        var partner = await AccessDirectory.Parties(db).SingleOrDefaultAsync(p => p.Id == partnerId, ct)
            ?? throw new NotFoundException($"Партнёр {partnerId} не найден.");
        var employee = orgEmployeeId is { } id
            ? await db.OrgEmployees.AsNoTracking().SingleOrDefaultAsync(e => e.Id == id, ct) ?? throw new NotFoundException($"Сотрудник партнёра {id} не найден.")
            : null;
        var signer = employee is null ? partner.Kind == PartyKind.Organization ? null : partner : await AccessDirectory.Parties(db).SingleAsync(p => p.Id == employee.PersonId, ct);
        return (partner, employee, signer);
    }

    private sealed record Links(IReadOnlyDictionary<string, Employee> Employees, IReadOnlyDictionary<string, PartnerAccount> Partners);

    private static async Task<Links> LinksAsync(PartiesDbContext db, CancellationToken ct) => new(
        await AccessDirectory.Employees(db).Where(e => e.AccountSubject != null).ToDictionaryAsync(e => e.AccountSubject!, ct),
        await db.PartnerAccounts.AsNoTracking().ToDictionaryAsync(a => a.Subject, ct));

    private static async Task<List<AccountRow>> RowsAsync(PartiesDbContext db, IAccountDirectory directory, AccountJournal journal, CancellationToken ct)
    {
        var members = await directory.MembersAsync(ct);
        var links = await LinksAsync(db, ct);
        var names = await AccessDirectory.NamesAsync(db, links.Employees.Values.Select(e => e.Id), ct);
        var units = await db.OrgUnits.AsNoTracking().ToDictionaryAsync(u => u.Id, ct);
        var partyIds = links.Partners.Values.Select(a => a.PartyId).ToList();
        var parties = await AccessDirectory.Parties(db).Where(p => partyIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        var signerIds = links.Partners.Values.Select(a => a.OrgEmployeeId).OfType<long>().ToList();
        var signers = await (from e in db.OrgEmployees.AsNoTracking()
                             join p in AccessDirectory.Parties(db) on e.PersonId equals p.Id
                             where signerIds.Contains(e.Id)
                             select new { e.Id, p.Person, p.DisplayName })
            .ToDictionaryAsync(x => x.Id, x => EmployeeEndpoints.ShortName(x.Person, x.DisplayName), ct);
        var signIns = await journal.LastSignInsAsync([.. members.Select(m => m.Subject)], ct);
        return [.. members.Select(m =>
        {
            var last = signIns.TryGetValue(m.Subject, out var at) ? at : (DateTimeOffset?)null;
            var status = !m.Enabled ? AccountStatus.Blocked : last is null ? AccountStatus.New : AccountStatus.Active;
            if (links.Employees.GetValueOrDefault(m.Subject) is { } employee)
            {
                var name = names[employee.Id];
                return new AccountRow(
                    m.Subject, m.Login, m.Email, AccountKind.Employee, employee.PartyId, employee.Id, name.FullName,
                    $"{employee.PersonnelNumber} · {units.GetValueOrDefault(employee.UnitId)?.Name}", employee.UnitId, status, m.TwoFactor, last);
            }

            if (links.Partners.GetValueOrDefault(m.Subject) is { } link && parties.GetValueOrDefault(link.PartyId) is { } partner)
            {
                var kind = partner.Roles.FirstOrDefault(r => r.Kind == PartyRoleKind.Partner)?.PartnerKind == PartnerKind.Agent ? "Агент" : "Поставщик";
                var who = link.OrgEmployeeId is { } signer && signers.GetValueOrDefault(signer) is { } s ? $" · представитель {s}" : string.Empty;
                return new AccountRow(
                    m.Subject, m.Login, m.Email, AccountKind.Partner, partner.Id, null, partner.DisplayName, kind + who, null, status, m.TwoFactor, last);
            }

            return new AccountRow(
                m.Subject, m.Login, m.Email, m.Partner ? AccountKind.Partner : AccountKind.Employee, null, null, null, null, null, status, m.TwoFactor, last);
        }).OrderBy(r => r.PartyId is null ? 0 : 1).ThenBy(r => r.Login, StringComparer.OrdinalIgnoreCase)];
    }

    private static async Task<AccountCardDto> DetailsAsync(
        Account account, PartiesDbContext db, IAccountDirectory directory, AuditDbContext audit, CancellationToken ct)
    {
        var subject = account.Subject;
        var credentials = await directory.CredentialsAsync(subject, ct);
        var sessions = await directory.SessionsAsync(subject, ct);
        var employee = await AccessDirectory.Employees(db).SingleOrDefaultAsync(e => e.AccountSubject == subject, ct);
        var link = await db.PartnerAccounts.AsNoTracking().SingleOrDefaultAsync(a => a.Subject == subject, ct);
        var person = await PersonAsync(db, employee, link, ct);

        var entries = await audit.Entries.AsNoTracking()
            .Where(e => e.Account == subject || (employee != null && e.RootEntity == "parties.Employee" && e.RootId == employee.Id && e.Entity == "parties.AccessAssignment"))
            .OrderByDescending(e => e.OccurredAt).Take(50)
            .ToListAsync(ct);
        var signIns = entries.Where(e => e.Entity == AccountJournal.SignIn).ToList();
        var browsers = signIns
            .Select(e => (Session: e.Changes.FirstOrDefault(c => c.Field == "Session")?.New, Browser: e.Changes.FirstOrDefault(c => c.Field == "Browser")?.New))
            .Where(x => x.Session is not null)
            .DistinctBy(x => x.Session)
            .ToDictionary(x => x.Session!, x => x.Browser);
        var created = entries.LastOrDefault(e => e.Entity == AccountJournal.AccountAction && e.Changes.Any(c => c.Field == "Создана"));
        var status = !account.Enabled ? AccountStatus.Blocked : signIns.Count == 0 ? AccountStatus.New : AccountStatus.Active;
        var kind = link is not null || account.Partner ? AccountKind.Partner : AccountKind.Employee;
        return new AccountCardDto(
            subject, account.Login, account.Email, account.EmailVerified, kind, status, account.CreatedAt, created?.UserName, person, credentials.TwoFactor,
            account.TwoFactorRequired, credentials.PasswordChangedAt, signIns.FirstOrDefault()?.OccurredAt,
            [.. sessions.Select(s => new AccountSessionDto(s.Id, browsers.GetValueOrDefault(s.Id) ?? "Браузер", s.IpAddress, s.Started, s.LastAccess))],
            [.. entries.Take(10).Select(e => new AccountJournalLine(e.OccurredAt, Describe(e)))],
            RecordActions.Of(
                (UserAccountAction.ResetPassword, account.Enabled && !account.Federated),
                (UserAccountAction.EndSessions, sessions.Count > 0),
                (UserAccountAction.Block, account.Enabled),
                (UserAccountAction.Unblock, !account.Enabled),
                (UserAccountAction.Link, true),
                (UserAccountAction.Unlink, person is not null),
                (UserAccountAction.EditLogin, true),
                (UserAccountAction.AssignRole, employee is not null && employee.DismissedOn is null)), account.Federated);
    }

    private static async Task<AccountPersonDto?> PersonAsync(PartiesDbContext db, Employee? employee, PartnerAccount? link, CancellationToken ct)
    {
        if (employee is not null)
        {
            var party = await AccessDirectory.Parties(db).SingleAsync(p => p.Id == employee.PartyId, ct);
            var units = await db.OrgUnits.AsNoTracking().ToDictionaryAsync(u => u.Id, ct);
            return new AccountPersonDto(
                party.Id, party.DisplayName, party.Kind, [.. party.Roles.Select(r => r.Kind).Distinct()],
                $"{employee.PersonnelNumber} · {employee.Position} · {UnitTrail(units, employee.UnitId)}", employee.Id, null, null, null);
        }

        if (link is not null)
        {
            var partner = await AccessDirectory.Parties(db).SingleAsync(p => p.Id == link.PartyId, ct);
            if (link.OrgEmployeeId is { } id
                && await db.OrgEmployees.AsNoTracking().SingleOrDefaultAsync(e => e.Id == id, ct) is { } staff
                && await AccessDirectory.Parties(db).SingleOrDefaultAsync(p => p.Id == staff.PersonId, ct) is { } signer)
            {
                return new AccountPersonDto(
                    signer.Id, signer.DisplayName, signer.Kind, [.. signer.Roles.Select(r => r.Kind).Distinct()],
                    $"сотрудник {partner.DisplayName}{(staff.Position is { Length: > 0 } position ? ", " + position.ToLowerInvariant() : string.Empty)}",
                    null, staff.Id, partner.Id, partner.DisplayName);
            }

            return new AccountPersonDto(
                partner.Id, partner.DisplayName, partner.Kind, [.. partner.Roles.Select(r => r.Kind).Distinct()], partner.Unp is { } unp ? $"УНП {unp}" : null,
                null, null, partner.Id, partner.DisplayName);
        }

        return null;
    }

    /// <summary>A line of the account's journal: «Вход», «Заблокирована», «Назначена роль…».</summary>
    private static string Describe(AuditEntry entry) => entry.Entity switch
    {
        AccountJournal.SignIn => "Вход" + (entry.Changes.FirstOrDefault(c => c.Field == "Browser")?.New is { } browser ? $" · {browser}" : string.Empty),
        AccountJournal.AccountAction => string.Join("; ", entry.Changes.Where(c => c.Field != AccountJournal.LoginField).Select(c => c.New is null ? c.Field : $"{c.Field}: {c.New}"))
            + (entry.UserName is { } by ? $" · {by}" : string.Empty),
        _ => (entry.Action == AuditAction.Added ? "Назначена роль" : "Изменено назначение")
            + (entry.Changes.FirstOrDefault(c => c.Field == "Basis")?.New is { } basis ? $" · {basis}" : string.Empty)
            + (entry.UserName is { } who ? $" · {who}" : string.Empty),
    };

    /// <summary>«Минский филиал › Отдел продаж»: the unit under its parent, the head office left out.</summary>
    private static string UnitTrail(IReadOnlyDictionary<long, OrgUnit> units, long unitId) =>
        units.GetValueOrDefault(unitId) is { } unit
            ? unit.ParentId is { } parent && units.GetValueOrDefault(parent) is { ParentId: not null } above ? $"{above.Name} › {unit.Name}" : unit.Name
            : string.Empty;
}
