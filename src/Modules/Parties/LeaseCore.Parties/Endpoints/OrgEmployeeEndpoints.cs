using FluentValidation;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Persistence;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Masking;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Parties.Endpoints;

/// <param name="Name">The person's full name.</param>
/// <param name="WorkPhone">ORG-9: sensitive.</param>
/// <param name="WorkEmail">ORG-9: sensitive.</param>
/// <param name="CanSign">Signs today: works there, on the charter or on a valid power of attorney.</param>
public sealed record OrgEmployeeDto(
    long Id,
    long OrganizationId,
    long PersonId,
    string Name,
    string Position,
    string? Department,
    DateOnly? Since,
    [property: Sensitive] string? WorkPhone,
    [property: Sensitive] string? WorkEmail,
    IReadOnlyList<string> Mailings,
    SigningAuthority Authority,
    PowerOfAttorney? PowerOfAttorney,
    DateOnly? LeftOn,
    bool CanSign);

/// <summary>
/// Design P5: a person who works for the organization. <see cref="PersonId"/> picks a person already in the base;
/// otherwise <see cref="Person"/> creates one in the organization's unit. Only on creation: the person stays the same.
/// </summary>
/// <param name="Mailings">Copies of letters: <c>contracts</c>, <c>informing</c>.</param>
public sealed record SaveOrgEmployeeRequest(
    long? PersonId,
    PersonDto? Person,
    string Position,
    string? Department,
    DateOnly? Since,
    string? WorkPhone,
    string? WorkEmail,
    IReadOnlyList<string>? Mailings,
    SigningAuthority Authority,
    PowerOfAttorney? PowerOfAttorney,
    DateOnly? LeftOn);

public sealed class SaveOrgEmployeeRequestValidator : AbstractValidator<SaveOrgEmployeeRequest>
{
    public SaveOrgEmployeeRequestValidator()
    {
        RuleFor(r => r.Position).NotEmpty().MaximumLength(200).WithMessage("Укажите должность.");
        RuleFor(r => r.Department).MaximumLength(200);
        RuleFor(r => r.WorkEmail).EmailAddress().When(r => !string.IsNullOrWhiteSpace(r.WorkEmail)).WithMessage("Почта указана неверно.");
        RuleFor(r => r.Authority).IsInEnum();
        RuleFor(r => r.PowerOfAttorney).NotNull().When(r => r.Authority == SigningAuthority.PowerOfAttorney)
            .WithMessage("Для подписи по доверенности укажите её номер, дату выдачи и срок.");
    }
}

/// <summary>
/// Design P4, P5: the people of a client's or partner's organization: who signs, on what, until when. Read and written
/// through the organization, so they are visible exactly when it is (ORG-4).
/// </summary>
[Tags("Parties")]
public static class OrgEmployeeEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/parties/{id:long}/employees")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<Results<Ok<List<OrgEmployeeDto>>, NotFound>> List(
        long id, PartiesDbContext db, TimeProvider clock, CancellationToken ct)
    {
        if (!await db.Parties.AnyAsync(p => p.Id == id, ct))
        {
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(await QueryAsync(db, id, null, Today(clock), ct));
    }

    [NonTransactional]
    [WolverineGet("/api/parties/{id:long}/employees/{employeeId:long}")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<Results<Ok<OrgEmployeeDto>, NotFound>> Get(
        long id, long employeeId, PartiesDbContext db, TimeProvider clock, CancellationToken ct)
    {
        if (!await db.Parties.AnyAsync(p => p.Id == id, ct))
        {
            return TypedResults.NotFound();
        }

        var found = await QueryAsync(db, id, employeeId, Today(clock), ct);
        return found.Count == 0 ? TypedResults.NotFound() : TypedResults.Ok(found[0]);
    }

    // ORG-9: like the party itself, the people of an organization are edited by a deal manager who reads personal data.
    [WolverinePost("/api/parties/{id:long}/employees")]
    [Authorize(Policy = Policies.DealManager)]
    [Authorize(Policy = Policies.PiiRead)]
    public static async Task<Results<Created<OrgEmployeeDto>, NotFound>> Create(
        long id, SaveOrgEmployeeRequest request, PartiesDbContext db, DuplicateCheck duplicates, UnitScope scope, TimeProvider clock,
        CancellationToken ct)
    {
        var organization = await WritableOrganizationAsync(db, scope, id, ct);
        if (organization is null)
        {
            return TypedResults.NotFound();
        }

        long personId;
        if (request.PersonId is { } existing)
        {
            var person = await db.Parties.AsNoTracking().SingleOrDefaultAsync(p => p.Id == existing, ct);
            if (person is not { Kind: PartyKind.Individual })
            {
                throw new DomainException("Сотрудником организации может быть только физлицо из базы.");
            }

            personId = person.Id;
        }
        else
        {
            var details = request.Person ?? throw new DomainException("Выберите человека из базы или заполните его данные.");
            if (await duplicates.FindServingUnitAsync(null, details.DocumentType, details.DocumentNumber, null, ct) is { } unit)
            {
                throw new ConflictException($"Человек с таким документом уже есть в базе, его обслуживает «{unit}». Выберите его в поиске.");
            }

            var person = Party.CreateIndividual(details.ToDomain(), organization.OwnerUnitId, organization.OwnerUnitPath);
            person.DescribeChange(Today(clock), null);
            db.Parties.Add(person);
            await db.SaveChangesAsync(ct);
            personId = person.Id;
        }

        if (await db.OrgEmployees.AnyAsync(e => e.OrganizationId == id && e.PersonId == personId, ct))
        {
            throw new ConflictException("Этот человек уже есть среди сотрудников организации.");
        }

        var employee = OrgEmployee.Hire(id, personId);
        await ApplyAsync(db, employee, request, ct);
        db.OrgEmployees.Add(employee);
        await db.SaveChangesAsync(ct);
        var dto = (await QueryAsync(db, id, employee.Id, Today(clock), ct))[0];
        return TypedResults.Created($"/api/parties/{id}/employees/{employee.Id}", dto);
    }

    [WolverinePut("/api/parties/{id:long}/employees/{employeeId:long}")]
    [Authorize(Policy = Policies.DealManager)]
    [Authorize(Policy = Policies.PiiRead)]
    public static async Task<Results<Ok<OrgEmployeeDto>, NotFound>> Update(
        long id, long employeeId, SaveOrgEmployeeRequest request, PartiesDbContext db, UnitScope scope, TimeProvider clock, CancellationToken ct)
    {
        var organization = await WritableOrganizationAsync(db, scope, id, ct);
        var employee = organization is null ? null : await db.OrgEmployees.SingleOrDefaultAsync(e => e.Id == employeeId && e.OrganizationId == id, ct);
        if (employee is null)
        {
            return TypedResults.NotFound();
        }

        await ApplyAsync(db, employee, request, ct);
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok((await QueryAsync(db, id, employeeId, Today(clock), ct))[0]);
    }

    private static async Task ApplyAsync(PartiesDbContext db, OrgEmployee employee, SaveOrgEmployeeRequest request, CancellationToken ct)
    {
        // The scan is one of the organization's files (the «Файлы» tab).
        if (request.PowerOfAttorney?.FileId is { } fileId
            && !await db.PartyFiles.AnyAsync(f => f.Id == fileId && f.PartyId == employee.OrganizationId, ct))
        {
            throw new DomainException("Скан доверенности загружается в файлы организации.");
        }

        employee.Update(
            request.Position, request.Department, request.Since, request.WorkPhone, request.WorkEmail, request.Mailings ?? [], request.Authority,
            request.PowerOfAttorney, request.LeftOn);
    }

    /// <summary>An organization or an entrepreneur the caller sees and may write to (ORG-19).</summary>
    private static async Task<Party?> WritableOrganizationAsync(PartiesDbContext db, UnitScope scope, long id, CancellationToken ct)
    {
        var organization = await db.Parties.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, ct);
        if (organization is null)
        {
            return null;
        }

        if (organization.Kind == PartyKind.Individual)
        {
            throw new DomainException("Сотрудники бывают у организации или ИП, не у физлица.");
        }

        scope.EnsureWritable(organization.OwnerUnitPath.ToString());
        return organization;
    }

    private static async Task<List<OrgEmployeeDto>> QueryAsync(PartiesDbContext db, long organizationId, long? employeeId, DateOnly today, CancellationToken ct)
    {
        var rows = await (from e in db.OrgEmployees.AsNoTracking()
                          join p in db.Parties.AsNoTracking() on e.PersonId equals p.Id
                          where e.OrganizationId == organizationId && (employeeId == null || e.Id == employeeId)
                          select new { Employee = e, p.DisplayName })
            .ToListAsync(ct);

        // Those who left go last; then by name.
        return rows
            .OrderBy(r => r.Employee.LeftOn is not null && r.Employee.LeftOn < today)
            .ThenBy(r => r.DisplayName, StringComparer.CurrentCulture)
            .Select(r => new OrgEmployeeDto(
                r.Employee.Id, r.Employee.OrganizationId, r.Employee.PersonId, r.DisplayName, r.Employee.Position, r.Employee.Department,
                r.Employee.Since, r.Employee.WorkPhone, r.Employee.WorkEmail, r.Employee.Mailings, r.Employee.Authority,
                r.Employee.PowerOfAttorney, r.Employee.LeftOn, r.Employee.CanSign(today)))
            .ToList();
    }

    private static DateOnly Today(TimeProvider clock) => DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
}
