using System.Text.Json.Nodes;

namespace LeaseCore.Products.Contracts;

/// <summary>Client types a product accepts (PRD-1). Same values as the party kinds in Parties.</summary>
public enum ClientType
{
    Individual = 1,
    Entrepreneur = 2,
    Organization = 3,
}

/// <summary>SCH-1 schedule types a product allows.</summary>
public enum ScheduleType
{
    Annuity = 1,
    Differentiated = 2,
    Seasonal = 3,
}

/// <summary>APP-1: query (Wolverine mediator) for the published product version in force on a date.</summary>
public sealed record GetActiveProductVersion(long ProductId, DateOnly Date);

/// <param name="ProductVersionId"><c>null</c> when no published version covers the date.</param>
public sealed record ActiveProductVersion(long? ProductVersionId, int? Version);

/// <summary>
/// FRM-6: query (Wolverine mediator) that applies a product version to application terms: computes the rate,
/// minimum advance and commission of each item and checks the ranges and eligibility rules (PRD-3).
/// </summary>
public sealed record EvaluateProductTerms(long ProductVersionId, ApplicationTerms Terms);

/// <param name="Extra">Additional application fields keyed by characteristic code (PRD-2).</param>
/// <param name="Indexes">Index values (e.g. the refinancing rate) for rates of kind «index + margin».</param>
public sealed record ApplicationTerms(
    DateOnly Date,
    ClientType ClientType,
    string Currency,
    int TermMonths,
    decimal AdvancePercent,
    ScheduleType ScheduleType,
    IReadOnlyList<ApplicationItem> Items,
    JsonObject? Extra = null,
    IReadOnlyDictionary<string, decimal>? Indexes = null);

/// <param name="Characteristics">Values keyed by characteristic code, as validated by the Catalog (CHR-4).</param>
public sealed record ApplicationItem(long AssetTypeId, decimal Cost, JsonObject? Characteristics);

/// <summary>
/// FRM-8: a formula's expression next to its result, so a contract revision can store both and a later product
/// version never changes a signed contract. <see cref="Expression"/> is <c>null</c> for a fixed value.
/// </summary>
/// <param name="Inputs">FRM-9: the variables, index values and table rows the value came from.</param>
public sealed record EvaluatedFormula(string Code, string? Expression, decimal? Value, string? Error, IReadOnlyList<FormulaTrace>? Inputs = null)
{
    /// <summary>Value equality, the inputs compared item by item.</summary>
    public bool Equals(EvaluatedFormula? other) =>
        other is not null && Code == other.Code && Expression == other.Expression && Value == other.Value && Error == other.Error
        && (Inputs ?? []).SequenceEqual(other.Inputs ?? []);

    public override int GetHashCode() => HashCode.Combine(Code, Expression, Value, Error);
}

/// <summary>FRM-9: one input of a formula, e.g. <c>item.chr.age</c> = <c>3</c>. Values are invariant text: numbers
/// with a dot, dates as <c>yyyy-MM-dd</c>, <c>true</c>/<c>false</c>; <c>null</c> when the variable is empty.</summary>
public sealed record FormulaTrace(string Name, string? Value);

public sealed record ItemTerms(int Index, EvaluatedFormula Rate, EvaluatedFormula MinAdvance, EvaluatedFormula Commission);

/// <param name="Path">Path of the field the error belongs to, e.g. <c>terms.advancePercent</c> or <c>items[0]</c>.</param>
public sealed record TermsViolation(string Path, string Message, string? Rule = null);

/// <param name="AgentFeePercent">PRD-7: the agent's fee, percent of the financed amount, when the application has an agent.</param>
public sealed record ProductTermsEvaluation(IReadOnlyList<ItemTerms> Items, IReadOnlyList<TermsViolation> Violations, decimal AgentFeePercent = 0)
{
    public bool IsEligible => Violations.Count == 0;
}

/// <summary>PRD-2 sections of an application form, as other modules see them.</summary>
public enum ApplicationSection
{
    Client = 1,
    Items,
    Terms,
    Participants,
    Files,
    Extra,
}

/// <summary>
/// APP-1, APP-4: query (Wolverine mediator) for what an application on a product version needs: the product, the
/// version, and the form's sections and additional fields with their required flags.
/// </summary>
public sealed record GetProductVersionSummary(long ProductVersionId);

/// <param name="Sections">Enabled sections only; <c>Required</c> on a list section means at least one entry.</param>
/// <param name="Schedule">What the payment schedule takes from the product (SCH-1, SCH-2).</param>
/// <param name="Contract">What a contract on the version takes from the product (CTR-2, PAY-3–5).</param>
/// <param name="ValidTo">Exclusive end of the version's period; <c>null</c> while open or for a draft.</param>
public sealed record ProductVersionSummary(
    long ProductId,
    string ProductCode,
    string ProductName,
    long ProductVersionId,
    int Number,
    bool IsPublished,
    IReadOnlyList<ClientType> ClientTypes,
    IReadOnlyList<long> AssetTypeIds,
    IReadOnlyList<FormSectionRule> Sections,
    IReadOnlyList<ExtraFieldRule> ExtraFields,
    ScheduleSettings Schedule,
    ContractSettings Contract,
    DateOnly? ValidFrom,
    DateOnly? ValidTo,
    ApplicationFormOptions? FormOptions = null);

public sealed record ApplicationFormOptions(
    bool ManufacturerSubsidy = true, bool MonthlyInsurancePremium = true, bool BynSettlement = true,
    bool Leaseback = true, bool Collateral = true);

/// <param name="SeasonalCoefficients">Weights of cost reimbursement by month, January to December.</param>
public sealed record ScheduleSettings(decimal VatPercent, decimal BuyoutPercent, IReadOnlyList<decimal> SeasonalCoefficients);

/// <param name="NumberMask">CTR-2: see <see cref="ContractNumberMask"/>.</param>
/// <param name="ExchangeRateMarkupPercent">PAY-3: NBRB rate on the payment date ± this percent.</param>
/// <param name="AllocationStrategy">PAY-4: the default allocation order, e.g. <c>PenaltiesOverdueCurrent</c>.</param>
/// <param name="PenaltyRatePerDay">PAY-5: percent of the overdue amount per day.</param>
/// <param name="AgentFeePercent">PRD-7: the agent's fee, percent of the financed amount.</param>
public sealed record ContractSettings(
    string NumberMask, decimal ExchangeRateMarkupPercent, string AllocationStrategy, decimal PenaltyRatePerDay, decimal AgentFeePercent = 0);

public sealed record FormSectionRule(ApplicationSection Section, bool Required);

public sealed record ExtraFieldRule(string Code, bool Required);

/// <summary>
/// FRM-10: query (Wolverine mediator) for the products whose formulas read a dictionary with <c>lookup()</c>. The
/// dictionary's «Где используется» and the check before deleting it are built from it (вне ТЗ).
/// </summary>
public sealed record GetDictionaryLookups(string DictionaryCode);

public sealed record DictionaryLookups(IReadOnlyList<DictionaryLookupUse> Products);

/// <param name="Versions">Numbers of the product's versions, drafts included, whose formulas read the dictionary.</param>
public sealed record DictionaryLookupUse(long ProductId, string Code, string Name, IReadOnlyList<int> Versions);
