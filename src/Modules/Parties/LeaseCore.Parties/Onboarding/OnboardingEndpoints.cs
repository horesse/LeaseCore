using FluentValidation;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Parties.Access;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Persistence;
using LeaseCore.Parties.Seeding;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Scoping;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Wolverine;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Parties.Onboarding;

/// <summary>What the platform said about the company's first administrator; the head office they join.</summary>
public sealed record OnboardingDto(string Email, string LastName, string FirstName, string? MiddleName, string PersonnelNumber, string UnitName);

/// <summary>The administrator's own card: what the platform does not keep.</summary>
public sealed record CompleteOnboardingRequest(string? MiddleName, DateOnly BirthDate, string DocumentType, string DocumentNumber, string Position);

public sealed class CompleteOnboardingRequestValidator : AbstractValidator<CompleteOnboardingRequest>
{
    public CompleteOnboardingRequestValidator()
    {
        RuleFor(r => r.DocumentType).NotEmpty().MaximumLength(40);
        RuleFor(r => r.DocumentNumber).NotEmpty().MaximumLength(40);
        RuleFor(r => r.Position).NotEmpty().MaximumLength(200);
        RuleFor(r => r.MiddleName).MaximumLength(100);
        RuleFor(r => r.BirthDate).GreaterThan(new DateOnly(1900, 1, 1));
    }
}

/// <summary>
/// The first sign-in of a company's first administrator (docs/platform.md): they are not an employee yet, so no policy
/// but <see cref="Policies.Authenticated"/> lets them in, and only to their own pending card. Completing it hires them in
/// the head office with the roles «Администратор доступа» and «Администратор НСИ» of the whole company (ORG-17).
/// </summary>
[Tags("Onboarding")]
[SystemHandler("The administrator is not an employee yet: no unit of theirs filters the head office.")]
public static class OnboardingEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/onboarding", OperationId = "GetOnboarding")]
    [Authorize(Policy = Policies.Authenticated)]
    public static async Task<Results<Ok<OnboardingDto>, NotFound>> Get(HttpContext http, PartiesDbContext db, CancellationToken ct)
    {
        var pending = await FindAsync(http, db, ct);
        if (pending is null)
        {
            return TypedResults.NotFound();
        }

        var office = await HeadOfficeAsync(db, ct);
        return TypedResults.Ok(new OnboardingDto(pending.Email, pending.LastName, pending.FirstName, pending.MiddleName, pending.PersonnelNumber, office.Name));
    }

    [WolverinePost("/api/onboarding", OperationId = "CompleteOnboarding")]
    [Authorize(Policy = Policies.Authenticated)]
    public static async Task<(Results<Ok<OnboardingDto>, NotFound>, OutgoingMessages)> Complete(
        CompleteOnboardingRequest request, HttpContext http, PartiesDbContext db, IUserUnitDirectory directory, TimeProvider clock,
        ILogger<PendingAdministrator> logger, CancellationToken ct)
    {
        var pending = await FindAsync(http, db, ct);
        if (pending is null)
        {
            return (TypedResults.NotFound(), []);
        }

        var office = await HeadOfficeAsync(db, ct);
        var person = new PersonDetails
        {
            LastName = pending.LastName,
            FirstName = pending.FirstName,
            MiddleName = request.MiddleName ?? pending.MiddleName,
            BirthDate = request.BirthDate,
            DocumentType = request.DocumentType,
            DocumentNumber = request.DocumentNumber,
        };
        var party = Party.CreateIndividual(person, office.Id, office.Path);
        db.Parties.Add(party);
        await db.SaveChangesAsync(ct);

        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var employee = Employee.Hire(party, pending.PersonnelNumber, pending.AccountSubject, request.Position, office, today);
        db.Employees.Add(employee);
        db.PendingAdministrators.Remove(pending);
        await db.SaveChangesAsync(ct);
        var roles = await AccessRoleTemplates.EnsureAsync(db, clock.GetUtcNow(), ct);
        PartiesSeeder.Administer(db, employee, roles, clock.GetUtcNow(), today, "Первый администратор компании");
        await db.SaveChangesAsync(ct);
        await directory.InvalidateAsync(pending.AccountSubject, ct);
        PartiesLog.AdministratorOnboarded(logger, pending.AccountSubject, employee.Id);

        // ORG-17: the account becomes an employee of the head office in OpenFGA with the roles of an administrator.
        return (
            TypedResults.Ok(new OnboardingDto(pending.Email, person.LastName, person.FirstName, person.MiddleName, pending.PersonnelNumber, office.Name)),
            [new SyncAccountAccess(pending.AccountSubject)]);
    }

    private static Task<PendingAdministrator?> FindAsync(HttpContext http, PartiesDbContext db, CancellationToken ct)
    {
        var subject = http.User.FindFirst("sub")?.Value;
        return subject is null
            ? Task.FromResult<PendingAdministrator?>(null)
            : db.PendingAdministrators.SingleOrDefaultAsync(a => a.AccountSubject == subject, ct);
    }

    private static async Task<OrgUnit> HeadOfficeAsync(PartiesDbContext db, CancellationToken ct) =>
        await db.OrgUnits.IgnoreQueryFilters().SingleOrDefaultAsync(u => u.Code == PartiesSeeder.HeadOffice, ct)
        ?? throw new NotFoundException("В компании нет головного подразделения.");
}
