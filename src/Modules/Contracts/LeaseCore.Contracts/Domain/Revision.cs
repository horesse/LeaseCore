using System.Text.Json.Nodes;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Infrastructure.Auditing;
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

/// <summary>
/// A legally significant state of a contract: the first contract or a supplementary agreement. A revision is a row
/// with the full snapshot, not a delta, and a signed revision never changes. <see cref="SignedAt"/> is when we
/// learned of it and <see cref="EffectiveFrom"/> the date it applies from (CTR-4); the schedule belongs to the
/// revision (SCH-4).
/// </summary>
public sealed class Revision : IAuditedPart
{
    Type IAuditedPart.AuditRootType => typeof(Contract);

    long IAuditedPart.AuditRootId => ContractId;

    private Revision()
    {
    }

    public long Id { get; private set; }

    public long ContractId { get; private set; }

    /// <summary>1 for the first contract, then one per supplementary agreement.</summary>
    public int Number { get; private set; }

    public RevisionKind Kind { get; private set; }

    /// <summary>The date on the paper.</summary>
    public DateOnly SignedOn { get; private set; }

    /// <summary>CTR-4: the moment the signed revision was recorded, «when we learned».</summary>
    public DateTimeOffset SignedAt { get; private set; }

    public DateOnly EffectiveFrom { get; private set; }

    public RevisionSnapshot Snapshot { get; private set; } = null!;

    public PaymentSchedule Schedule { get; private set; } = null!;

    public string? SignedBy { get; private set; }

    public string? SignedByName { get; private set; }

    /// <summary>CTR-3: the ground of a supplementary agreement (the client's letter, the reason for termination).</summary>
    public string? Basis { get; private set; }

    /// <summary>CTR-6: the draft the revision was signed from; <c>null</c> for the first one.</summary>
    public long? DraftId { get; private set; }

    /// <summary>CTR-1: the first revision, effective from the signing date.</summary>
    public static Revision Initial(Contract contract, RevisionSnapshot snapshot, PaymentSchedule schedule, DateOnly signedOn, Actor actor, DateTimeOffset now) => new()
    {
        ContractId = contract.Id,
        Number = 1,
        Kind = RevisionKind.Initial,
        SignedOn = signedOn,
        SignedAt = now,
        EffectiveFrom = signedOn,
        Snapshot = snapshot,
        Schedule = schedule,
        SignedBy = actor.Subject,
        SignedByName = actor.Name,
    };

    /// <summary>
    /// CTR-3, CTR-4: a supplementary agreement signed from a draft. <paramref name="now"/> is when we learned of it,
    /// <paramref name="effectiveFrom"/> may be in the past.
    /// </summary>
    public static Revision Supplementary(
        RevisionDraft draft, DraftPayload payload, Actor actor, DateTimeOffset now) => new()
    {
        ContractId = draft.ContractId,
        Number = draft.Number,
        Kind = draft.Kind,
        SignedOn = payload.SignedOn,
        SignedAt = now,
        EffectiveFrom = payload.EffectiveFrom,
        Snapshot = payload.Snapshot,
        Schedule = payload.Schedule,
        SignedBy = actor.Subject,
        SignedByName = actor.Name,
        Basis = payload.Basis,
        DraftId = draft.Id,
    };

    /// <summary>SCH-6: the system's revision after a new index value; signed «today» and effective from the value's date.</summary>
    public static Revision RateChange(
        long contractId, int number, DateOnly signedOn, DateOnly effectiveFrom, RevisionSnapshot snapshot, PaymentSchedule schedule, string basis, DateTimeOffset now) => new()
    {
        ContractId = contractId,
        Number = number,
        Kind = RevisionKind.RateChange,
        SignedOn = signedOn,
        SignedAt = now,
        EffectiveFrom = effectiveFrom,
        Snapshot = snapshot,
        Schedule = schedule,
        SignedBy = null,
        SignedByName = "Система",
        Basis = basis,
    };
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
    IReadOnlyList<DictionaryValue> Dictionaries);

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
    EvaluatedFormula Commission);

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
    IReadOnlyList<ManualPrincipal>? ManualPrincipal = null);

/// <summary>SCH-7: the cost reimbursement of lease payment <paramref name="Number"/> set by hand in an individual schedule.</summary>
public sealed record ManualPrincipal(int Number, decimal Principal);
