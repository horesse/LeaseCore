using System.Text.Json.Nodes;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain.Events;
using LeaseCore.Origination.Contracts;
using LeaseCore.Parties.Contracts;
using LeaseCore.Products.Contracts;

namespace LeaseCore.Contracts.Domain;

/// <summary>
/// CTR-3 revision kinds: the first contract and the kinds of supplementary agreement. The kind decides which fields
/// the agreement may change (<see cref="Revisions.RevisionKinds"/>).
/// </summary>
public enum RevisionKind
{
    Initial = 1,

    /// <summary>Изменение графика (реструктуризация): term, schedule type, payment day, buyout, rates.</summary>
    Restructuring,

    /// <summary>Смена реквизитов: the client's details, taken from its card.</summary>
    Details,

    /// <summary>Замена предмета: the characteristics of the items, at the same cost.</summary>
    ItemReplacement,

    /// <summary>Изменение участников: guarantors, co-lessees, agents.</summary>
    Participants,

    /// <summary>Досрочный выкуп: the remaining cost is due at once on the effective date.</summary>
    EarlyBuyout,

    /// <summary>Расторжение: no payments after the effective date; the contract is terminated.</summary>
    Termination,

    /// <summary>
    /// SCH-6: the index of a floating rate changed. Made by the system, not from a draft: the rates of «index + margin»
    /// items and the schedule from the date of the new index value.
    /// </summary>
    RateChange,
}

/// <summary>The dates that place a revision on the contract's timeline (CTR-4, CTR-5).</summary>
public interface IRevisionDates
{
    long Id { get; }

    int Number { get; }

    RevisionKind Kind { get; }

    DateOnly SignedOn { get; }

    DateTimeOffset SignedAt { get; }

    DateOnly EffectiveFrom { get; }
}

/// <summary>
/// A legally significant state of a contract: the first contract or a supplementary agreement, with the full snapshot,
/// not a delta. A document projected from <see cref="RevisionRecorded"/> (docs/marten.md); the event is the truth, and a
/// signed revision never changes. <see cref="SignedAt"/> is when we learned of it and <see cref="EffectiveFrom"/> the
/// date it applies from (CTR-4); the schedule belongs to the revision (SCH-4).
/// </summary>
public sealed class Revision : IRevisionDates
{
    public long Id { get; init; }

    public long ContractId { get; init; }

    /// <summary>1 for the first contract, then one per supplementary agreement.</summary>
    public int Number { get; init; }

    public RevisionKind Kind { get; init; }

    /// <summary>The date on the paper.</summary>
    public DateOnly SignedOn { get; init; }

    /// <summary>CTR-4: the moment the signed revision was recorded, «when we learned».</summary>
    public DateTimeOffset SignedAt { get; init; }

    public DateOnly EffectiveFrom { get; init; }

    public RevisionSnapshot Snapshot { get; init; } = null!;

    public PaymentSchedule Schedule { get; init; } = null!;

    public string? SignedBy { get; init; }

    public string? SignedByName { get; init; }

    /// <summary>CTR-3: the ground of a supplementary agreement (the client's letter, the reason for termination).</summary>
    public string? Basis { get; init; }

    /// <summary>CTR-6: the draft the revision was signed from; <c>null</c> for the first one and the system's.</summary>
    public long? DraftId { get; init; }

    public static Revision From(long contractId, RevisionRecorded e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return new()
        {
            Id = e.RevisionId,
            ContractId = contractId,
            Number = e.Number,
            Kind = e.Kind,
            SignedOn = e.SignedOn,
            SignedAt = e.At,
            EffectiveFrom = e.EffectiveFrom,
            Snapshot = e.Snapshot,
            Schedule = e.Schedule,
            SignedBy = e.By.Subject,
            SignedByName = e.By.Name,
            Basis = e.Basis,
            DraftId = e.DraftId,
        };
    }
}

// CTR-1: the snapshot of a revision. Everything the contract says is copied here when it is signed, including the
// names of dictionary values on the date (code + name) and, for the product's formulas, both the expression and
// its result (FRM-8): later edits of parties, dictionaries or the product never change a signed revision (E4).

/// <param name="Financed">Cost less the advance, from the schedule.</param>
public sealed record RevisionSnapshot(
    ApplicationRef Application,
    ProductRef Product,
    PartyCard Client,
    IReadOnlyList<ParticipantCard> Participants,
    IReadOnlyList<PartyCard> Suppliers,
    IReadOnlyList<ItemSnapshot> Items,
    TermsSnapshot Terms,
    decimal Financed,
    IReadOnlyList<ExtraValue> Extra,
    IReadOnlyList<FileRef> Files,
    IReadOnlyList<DictionaryValue> Dictionaries,
    LeasebackDetails? Leaseback = null,
    IReadOnlyList<PledgedAsset>? Collateral = null);

public sealed record ApplicationRef(long Id, string Number, DateOnly Date);

public sealed record ProductRef(long Id, string Code, string Name, long VersionId, int VersionNumber, DateOnly? ValidFrom, DateOnly? ValidTo);

/// <summary>A party as it was at signing, with the names of its dictionary codes on the date.</summary>
public sealed record PartyCard(PartySnapshot Party, string? LegalFormName, string? DocumentTypeName);

/// <param name="Role"><c>Guarantor</c>, <c>CoLessee</c> or <c>Agent</c>.</param>
public sealed record ParticipantCard(string Role, string RoleName, PartyCard Card);

/// <summary>An item with the name of its asset type and every characteristic's name and value (FRM-8 formulas per item).</summary>
/// <param name="Index">Position in the application, from 0.</param>
/// <param name="Values">The raw values keyed by characteristic code, as the application stored them.</param>
public sealed record ItemSnapshot(
    int Index,
    long AssetTypeId,
    string AssetTypeCode,
    string AssetTypeName,
    long SchemaVersionId,
    int SchemaVersion,
    decimal Cost,
    long? SupplierId,
    IReadOnlyList<CharacteristicValue> Characteristics,
    JsonObject Values,
    EvaluatedFormula Rate,
    EvaluatedFormula MinAdvance,
    EvaluatedFormula Commission,
    decimal? ManufacturerSubsidy = null,
    string? SubsidyBasis = null,
    LeaseCore.Catalog.Contracts.AssetOperationsConfiguration? Operations = null,
    decimal? PurchasePrice = null,
    string? PurchaseCurrency = null,
    decimal? PurchaseExchangeRate = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public decimal OriginalPrice => PurchasePrice ?? Cost + (ManufacturerSubsidy ?? 0);
}

/// <param name="Type">CHR-1 type, e.g. <c>Dictionary</c>.</param>
/// <param name="Value">The raw value; <c>null</c> when empty.</param>
/// <param name="Display">A dictionary value's name (or names, comma-separated) on the date; <c>null</c> for other types.</param>
/// <param name="Sensitive">ORG-9: the definition's flag at signing; the contract card masks the value without <c>pii.read</c>.</param>
public sealed record CharacteristicValue(
    string Code, string Name, string Type, string? Unit, string? DictionaryCode, JsonNode? Value, string? Display, bool Sensitive = false);

/// <summary>An additional field of the application (PRD-2), as the application stored it.</summary>
public sealed record ExtraValue(string Code, JsonNode? Value);

/// <param name="Internal">ORG-10: for staff only; a partner's contract card leaves it out.</param>
public sealed record FileRef(long FileId, string Name, bool Internal = false);

/// <summary>CTR-1: a dictionary value used by the contract, with its name on <paramref name="OnDate"/>.</summary>
public sealed record DictionaryValue(string DictionaryCode, string Code, string? Name, DateOnly OnDate);

/// <summary>The application's terms and what the contract takes from the product version (SCH-1, SCH-2, PAY-3–5).</summary>
public sealed record TermsSnapshot(
    string Currency,
    int TermMonths,
    decimal AdvancePercent,
    ScheduleType ScheduleType,
    int PaymentDay,
    DateOnly ScheduleStart,
    decimal VatPercent,
    decimal BuyoutPercent,
    IReadOnlyList<decimal>? SeasonalCoefficients,
    decimal ExchangeRateMarkupPercent,
    string AllocationStrategy,
    decimal PenaltyRatePerDay,
    decimal AgentFeePercent = 0,
    decimal? AgentFee = null,
    IReadOnlyList<ManualPrincipal>? ManualPrincipal = null,
    bool BynSettlement = false,
    decimal? MonthlyInsurancePremium = null);

/// <summary>SCH-7: the cost reimbursement of lease payment <paramref name="Number"/> set by hand in an individual schedule.</summary>
public sealed record ManualPrincipal(int Number, decimal Principal);
