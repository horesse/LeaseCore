using FluentValidation;
using LeaseCore.Parties.Domain;
using LeaseCore.SharedKernel.Masking;

namespace LeaseCore.Parties.Endpoints;

/// <param name="BirthDate">ORG-9: sensitive.</param>
/// <param name="DocumentNumber">ORG-9: sensitive, «МР *****12» without <c>pii.read</c>.</param>
public sealed record PersonDto(
    string LastName,
    string FirstName,
    string? MiddleName,
    [property: Sensitive] DateOnly BirthDate,
    string DocumentType,
    [property: Sensitive] string DocumentNumber)
{
    internal PersonDetails ToDomain() => new()
    {
        LastName = LastName,
        FirstName = FirstName,
        MiddleName = MiddleName,
        BirthDate = BirthDate,
        DocumentType = DocumentType,
        DocumentNumber = DocumentNumber,
    };

    internal static PersonDto? From(PersonDetails? p) =>
        p is null ? null : new(p.LastName, p.FirstName, p.MiddleName, p.BirthDate, p.DocumentType, p.DocumentNumber);
}

public sealed record OrganizationDto(string Name, string LegalForm, string? HeadName)
{
    internal OrganizationDetails ToDomain() => new() { Name = Name, LegalForm = LegalForm, HeadName = HeadName };

    internal static OrganizationDto? From(OrganizationDetails? o) => o is null ? null : new(o.Name, o.LegalForm, o.HeadName);
}

public sealed record PartyDto(
    long Id,
    PartyKind Kind,
    string DisplayName,
    string? Unp,
    PersonDto? Person,
    OrganizationDto? Organization,
    IReadOnlyList<PartyRole> Roles,
    IReadOnlyList<Contact> Contacts,
    IReadOnlyList<Address> Addresses,
    IReadOnlyList<BankAccount> BankAccounts,
    [property: Sensitive] ComplianceStatus Compliance,
    long OwnerUnitId)
{
    internal static PartyDto From(Party p) => new(
        p.Id, p.Kind, p.DisplayName, p.Unp, PersonDto.From(p.Person), OrganizationDto.From(p.Organization),
        p.Roles, p.Contacts, p.Addresses, p.BankAccounts, p.Compliance, p.OwnerUnitId);
}

public sealed record PartyListItem(
    long Id, PartyKind Kind, string DisplayName, string? Unp, IReadOnlyList<PartyRole> Roles, [property: Sensitive] ComplianceStatus Compliance, long OwnerUnitId);

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

public sealed record SavePartyRequest(
    PartyKind Kind,
    PersonDto? Person,
    OrganizationDto? Organization,
    string? Unp,
    IReadOnlyList<PartyRole>? Roles,
    IReadOnlyList<Contact>? Contacts,
    IReadOnlyList<Address>? Addresses,
    IReadOnlyList<BankAccount>? BankAccounts);

public sealed class SavePartyRequestValidator : AbstractValidator<SavePartyRequest>
{
    public SavePartyRequestValidator()
    {
        RuleFor(r => r.Kind).IsInEnum();
        RuleFor(r => r.Person).NotNull().When(r => r.Kind is PartyKind.Individual or PartyKind.Entrepreneur)
            .WithMessage("Для физлица и ИП заполните данные физлица.");
        RuleFor(r => r.Organization).NotNull().When(r => r.Kind == PartyKind.Organization)
            .WithMessage("Для юрлица заполните наименование и ОПФ.");
        RuleFor(r => r.Unp).NotEmpty().When(r => r.Kind != PartyKind.Individual).WithMessage("УНП обязателен.");
        RuleFor(r => r.Unp).Must(u => Domain.Unp.IsValid(u!.Trim().ToUpperInvariant()))
            .When(r => !string.IsNullOrWhiteSpace(r.Unp)).WithMessage("УНП: 9 цифр или латинских заглавных букв.");
        RuleForEach(r => r.Roles).Must(role => role.Kind != PartyRoleKind.Employee)
            .WithMessage("Роль работника назначается через раздел «Работники».");
        RuleForEach(r => r.Contacts).Must(c => !string.IsNullOrWhiteSpace(c.Value)).WithMessage("Пустой контакт.");
        RuleForEach(r => r.BankAccounts).Must(a => a.CurrencyCode is { Length: 3 } && !string.IsNullOrWhiteSpace(a.Iban))
            .WithMessage("Счёт: IBAN и валюта (ISO 4217) обязательны.");
    }
}

public sealed record CheckDuplicateRequest(string? Unp, string? DocumentType, string? DocumentNumber);

public sealed record DuplicateCheckResult(bool Exists, string? ServingUnitName);

/// <summary>One stored version of a party and what changed in it compared with the previous one.</summary>
public sealed record PartyVersionDto(
    DateTimeOffset ValidFrom,
    DateTimeOffset ValidTo,
    string Operation,
    string? ChangedBy,
    string? ChangedByName,
    string DisplayName,
    IReadOnlyList<PartyChangeDto> Changes);

/// <summary>A changed field: <see cref="Path"/> is the property path, e.g. <c>Person.LastName</c>.</summary>
public sealed record PartyChangeDto(string Path, object? OldValue, object? NewValue);
