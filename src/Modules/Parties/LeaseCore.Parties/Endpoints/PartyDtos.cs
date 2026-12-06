using System.Text.Json.Serialization;
using FluentValidation;
using LeaseCore.Infrastructure.Authorization;
using LeaseCore.Parties.Domain;
using LeaseCore.SharedKernel.Masking;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace LeaseCore.Parties.Endpoints;

/// <param name="BirthDate">ORG-9: sensitive.</param>
/// <param name="DocumentNumber">ORG-9: sensitive, «МР *****12» without <c>pii.read</c>.</param>
public sealed record PersonDto(
    string LastName,
    string FirstName,
    string? MiddleName,
    [property: Sensitive] DateOnly? BirthDate,
    string? DocumentType,
    [property: Sensitive] string? DocumentNumber)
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

/// <param name="HeadBasis">What the head acts on: <c>charter</c> or <c>poa</c>.</param>
/// <param name="Activity">The main activity, «46690 · Оптовая торговля машинами».</param>
public sealed record OrganizationDto(
    string Name,
    string LegalForm,
    string? HeadName,
    string? ShortName = null,
    string? HeadPosition = null,
    string? HeadBasis = null,
    DateOnly? RegisteredOn = null,
    string? Registrar = null,
    string? Activity = null)
{
    internal OrganizationDetails ToDomain() => new()
    {
        Name = Name,
        LegalForm = LegalForm,
        HeadName = HeadName,
        ShortName = ShortName,
        HeadPosition = HeadPosition,
        HeadBasis = HeadBasis,
        RegisteredOn = RegisteredOn,
        Registrar = Registrar,
        Activity = Activity,
    };

    internal static OrganizationDto? From(OrganizationDetails? o) =>
        o is null ? null : new(o.Name, o.LegalForm, o.HeadName, o.ShortName, o.HeadPosition, o.HeadBasis, o.RegisteredOn, o.Registrar, o.Activity);
}

/// <summary>The names the card shows next to the ids of a party: its manager, the partner who brought it, its contact.</summary>
public sealed record PartyNames(string? Manager, string? SourcePartner, string? ContactPerson);

/// <param name="Actions">ORG-20: what the caller may do with the party now; none for the party as it was (PER-4).</param>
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
    long OwnerUnitId,
    IReadOnlyList<PartyAction> Actions,
    long? ManagerId = null,
    ClientProfile? Client = null,
    PartnerProfile? Partner = null,
    DateOnly? EffectiveFrom = null,
    string? ChangeReason = null,
    PartyNames? Names = null)
{
    /// <param name="http">The request whose caller the actions are for; <c>null</c> for the party as it was.</param>
    internal static PartyDto From(Party p, HttpContext? http, PartyNames? names = null) => new(
        p.Id, p.Kind, p.DisplayName, p.Unp, PersonDto.From(p.Person), OrganizationDto.From(p.Organization),
        p.Roles, p.Contacts, p.Addresses, p.BankAccounts, p.Compliance, p.OwnerUnitId, http is null ? [] : ActionsOf(p, http),
        p.ManagerId, p.Client, p.Partner, p.EffectiveFrom, p.ChangeReason, names);

    /// <summary>ORG-20: editing asks <c>party.write</c> with <c>party.pii</c> (ORG-9) in the party's unit; the decision asks <c>party.check</c>.</summary>
    private static IReadOnlyList<PartyAction> ActionsOf(Party p, HttpContext http)
    {
        var path = p.OwnerUnitPath.ToString();
        return RecordActions.Of(
            (PartyAction.Edit, RecordActions.May(http, Policies.PartyWrite, path) && RecordActions.May(http, Policies.PartyPii, path)),
            (PartyAction.DecideCompliance, RecordActions.May(http, Policies.PartyCheck, path)));
    }
}

/// <summary>ORG-20: a step the caller may take on a party; each is one endpoint.</summary>
public enum PartyAction
{
    Edit,

    /// <summary>Record the compliance decision (PER-6).</summary>
    DecideCompliance,
}

/// <param name="HeadName">The organization's head, for the register's second line.</param>
/// <param name="ManagerName">The responsible employee.</param>
/// <param name="City">Of the legal address, or of the residence for a person (ORG-9: masked without pii.read).</param>
/// <param name="Contracts">Contracts of the client that have an account, as the caller sees them.</param>
/// <param name="OverdueContracts">Of them, with an overdue amount.</param>
/// <param name="OverdueByn">Design P2: their overdue amounts in BYN at today's rate; never shown to a partner (E7).</param>
/// <param name="Agreement">Design P3: the partner's agreement with the company.</param>
/// <param name="PartnerApplications">Design P3: applications of the last 30 days the partner takes part in.</param>
/// <param name="PartnerContracts">Design P3: contracts the partner takes part in.</param>
public sealed record PartyListItem(
    long Id,
    PartyKind Kind,
    string DisplayName,
    string? Unp,
    IReadOnlyList<PartyRole> Roles,
    [property: Sensitive] ComplianceStatus Compliance,
    long OwnerUnitId,
    string? HeadName,
    int Contracts,
    int OverdueContracts,
    string? ManagerName = null,
    [property: Sensitive(MaskMode.Full, When = nameof(PartyListItem.CityIsResidence))] string? City = null,
    decimal? OverdueByn = null,
    PartnerAgreementSummary? Agreement = null,
    int PartnerApplications = 0,
    int PartnerContracts = 0)
{
    /// <summary>The city comes from the residence address, which ORG-9 hides.</summary>
    [JsonIgnore]
    public bool CityIsResidence { get; init; }
}

/// <summary>Design P3 «Договор с партнёром»: the number, the end date and the commission.</summary>
public sealed record PartnerAgreementSummary(string? Number, DateOnly? ValidUntil, decimal? CommissionPercent);

/// <summary>
/// The register's filters (SRC-1) from the query string; Wolverine binds an <c>[AsParameters]</c> member only by its
/// <c>[FromQuery]</c>. <see cref="Search"/> is the name or the exact UNP.
/// </summary>
/// <param name="PartnerKind">Only partners of this kind (supplier or agent).</param>
/// <param name="UnitId">The unit with its subunits.</param>
/// <param name="Overdue">Only clients with an overdue contract.</param>
/// <param name="City">Design P1: the city of the legal address, or of the residence for a caller with pii.read.</param>
public sealed record PartyFilter(
    [FromQuery] string? Search,
    [FromQuery] PartyRoleKind? Role,
    [FromQuery] PartnerKind? PartnerKind,
    [FromQuery] PartyKind[]? Kind,
    [FromQuery] ComplianceStatus? Compliance,
    [FromQuery] long? UnitId,
    [FromQuery] bool? Overdue,
    [FromQuery] string? City,
    [FromQuery] long? ManagerId = null);

/// <summary>The register's role tabs: how many parties each would show with the other filters.</summary>
public sealed record PartyRoleCounts(int All, int Clients, int Partners, int Employees);

/// <summary>The kind tabs of a register page: how many parties each would show with the role and the other filters.</summary>
public sealed record PartyKindCounts(int All, int Individuals, int Entrepreneurs, int Organizations);

/// <param name="Cities">Design P1: the cities of the parties the other filters leave, for the «Город» filter.</param>
public sealed record PartyPage(
    IReadOnlyList<PartyListItem> Items, int Total, int Page, int PageSize, PartyRoleCounts Counts, PartyKindCounts Kinds, IReadOnlyList<string> Cities);

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

/// <param name="ManagerId">The responsible employee of the serving unit.</param>
/// <param name="Client">The client role's data; ignored unless the party is a client.</param>
/// <param name="Partner">The partner role's data; ignored unless the party is a partner.</param>
/// <param name="EffectiveFrom">Design P10: the date the change takes effect from; today when not given.</param>
/// <param name="ChangeReason">Why the change is made, kept in the history.</param>
/// <param name="RequestCompliance">Design P8: tell the compliance officers the new client waits for the check.</param>
public sealed record SavePartyRequest(
    PartyKind Kind,
    PersonDto? Person,
    OrganizationDto? Organization,
    string? Unp,
    IReadOnlyList<PartyRole>? Roles,
    IReadOnlyList<Contact>? Contacts,
    IReadOnlyList<Address>? Addresses,
    IReadOnlyList<BankAccount>? BankAccounts,
    long? ManagerId = null,
    ClientProfile? Client = null,
    PartnerProfile? Partner = null,
    DateOnly? EffectiveFrom = null,
    string? ChangeReason = null,
    bool RequestCompliance = false);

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
        RuleFor(r => r.ChangeReason).MaximumLength(500);
        RuleFor(r => r.Partner!.CommissionPercent).InclusiveBetween(0, 100).When(r => r.Partner?.CommissionPercent is not null)
            .WithMessage("Комиссия партнёра: от 0 до 100 %.");
    }
}

public sealed record CheckDuplicateRequest(string? Unp, string? DocumentType, string? DocumentNumber);

/// <param name="PartyId">The existing party, only when the caller sees it (ORG-7): otherwise just the serving unit.</param>
public sealed record DuplicateCheckResult(
    bool Exists, string? ServingUnitName, long? PartyId, string? DisplayName, IReadOnlyList<PartyRole>? Roles);

/// <summary>One stored version of a party and what changed in it compared with the previous one.</summary>
/// <param name="EffectiveFrom">Design P10: the date the editor said the change takes effect from.</param>
public sealed record PartyVersionDto(
    DateTimeOffset ValidFrom,
    DateTimeOffset ValidTo,
    string Operation,
    string? ChangedBy,
    string? ChangedByName,
    string DisplayName,
    IReadOnlyList<PartyChangeDto> Changes,
    DateOnly? EffectiveFrom = null,
    string? ChangeReason = null);

/// <summary>A changed field: <see cref="Path"/> is the property path, e.g. <c>Person.LastName</c>.</summary>
public sealed record PartyChangeDto(string Path, object? OldValue, object? NewValue);
