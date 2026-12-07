using LeaseCore.Products.Contracts;

namespace LeaseCore.Products.Domain;

/// <summary>How a rate, the minimum advance or the commission is set (PRD-1).</summary>
public enum PricingKind
{
    /// <summary>The value itself.</summary>
    Fixed = 1,

    /// <summary>An index (REF-4, e.g. the refinancing rate) on the application date plus the value as the margin.</summary>
    IndexMargin,

    /// <summary>A formula (section 4.12). <c>[product.baseRate]</c> and the like give it the value as a base.</summary>
    Formula,
}

/// <summary>PAY-4 default allocation order of a product's contracts.</summary>
public enum AllocationStrategy
{
    /// <summary>Penalties, then overdue charges, then current ones, oldest first.</summary>
    PenaltiesOverdueCurrent = 1,

    /// <summary>By the purpose stated in the payment.</summary>
    ByPurpose,
}

/// <param name="Value">The fixed value, the margin over the index, or the base the formula can use; percent.</param>
public sealed record Pricing(PricingKind Kind, decimal Value, string? IndexCode = null, string? Expression = null)
{
    public static Pricing Fixed(decimal value) => new(PricingKind.Fixed, value);
}

public sealed record NumberRange(decimal Min, decimal Max);

public sealed record AmountLimit(string Currency, decimal Min, decimal Max);

/// <summary>
/// PRD-1 parameters of a product version. Percentages are in percent: 12.5 means 12.5%.
/// <see cref="Rate"/> is the annual rate, <see cref="Advance"/> the minimum advance as a share of the item cost,
/// <see cref="Commission"/> a share of the financed amount.
/// </summary>
public sealed record ProductTerms
{
    public IReadOnlyList<long> AssetTypeIds { get; init; } = [];

    public IReadOnlyList<ClientType> ClientTypes { get; init; } = [ClientType.Individual, ClientType.Entrepreneur, ClientType.Organization];

    public IReadOnlyList<string> Currencies { get; init; } = ["BYN"];

    public NumberRange TermMonths { get; init; } = new(12, 60);

    public NumberRange AdvancePercent { get; init; } = new(0, 50);

    /// <summary>Limits of the financed amount per currency. A currency without a limit is not limited.</summary>
    public IReadOnlyList<AmountLimit> Amounts { get; init; } = [];

    public Pricing Rate { get; init; } = Pricing.Fixed(10);

    public Pricing Advance { get; init; } = Pricing.Fixed(10);

    public Pricing Commission { get; init; } = Pricing.Fixed(0);

    public IReadOnlyList<ScheduleType> ScheduleTypes { get; init; } = [ScheduleType.Annuity];

    /// <summary>SCH-1: weights of cost reimbursement by month, January to December, for the seasonal schedule.</summary>
    public IReadOnlyList<decimal> SeasonalCoefficients { get; init; } = [1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1];

    /// <summary>SCH-2: buyout value, percent of the item cost, paid with the last lease payment.</summary>
    public decimal BuyoutPercent { get; init; }

    /// <summary>SCH-2: VAT on the schedule lines, percent (20 is the standard rate in Belarus).</summary>
    public decimal VatPercent { get; init; } = 20;

    /// <summary>PAY-3: a payment in another currency is converted at the NBRB rate on the payment date ± this percent.</summary>
    public decimal ExchangeRateMarkupPercent { get; init; }

    public AllocationStrategy AllocationStrategy { get; init; } = AllocationStrategy.PenaltiesOverdueCurrent;

    /// <summary>PAY-5: penalty per day of delay, percent of the overdue amount.</summary>
    public decimal PenaltyRatePerDay { get; init; } = 0.1m;

    /// <summary>PRD-7: the agent's fee, percent of the financed amount; paid when the application has an agent.</summary>
    public decimal AgentFeePercent { get; init; }

    /// <summary>CTR-2: the mask of contract numbers, see <see cref="Contracts.ContractNumberMask"/>.</summary>
    public string ContractNumberMask { get; init; } = Contracts.ContractNumberMask.Default;
}

/// <summary>PRD-2 sections of the application form.</summary>
public enum FormSection
{
    Client = 1,
    Items,
    Terms,
    Participants,
    Files,
    Extra,
}

/// <param name="Required">For list sections (items, participants, files): at least one entry is needed.</param>
public sealed record FormSectionSettings(FormSection Section, int Order, bool Enabled, bool Required);

/// <summary>PRD-2: an additional application field is a characteristic from the catalog (section 4.3).</summary>
public sealed record ExtraField(long CharacteristicId, string Code, int Order, bool Required, string? Group);

public sealed record ApplicationForm
{
    /// <summary>Sections an application cannot do without: they are always on and required (APP-2).</summary>
    public static readonly IReadOnlySet<FormSection> Mandatory = new HashSet<FormSection> { FormSection.Client, FormSection.Items, FormSection.Terms };

    public IReadOnlyList<FormSectionSettings> Sections { get; init; } =
    [
        new(FormSection.Client, 1, true, true),
        new(FormSection.Items, 2, true, true),
        new(FormSection.Terms, 3, true, true),
        new(FormSection.Participants, 4, true, false),
        new(FormSection.Files, 5, true, false),
        new(FormSection.Extra, 6, false, false),
    ];

    public IReadOnlyList<ExtraField> ExtraFields { get; init; } = [];

    public ApplicationFormOptions Options { get; init; } = new();
}

/// <summary>
/// PRD-3 eligibility rule «condition → constraint», checked for every item of an application: when
/// <see cref="Condition"/> holds (or is empty), <see cref="Constraint"/> must hold, otherwise the application
/// gets <see cref="Message"/>. Example: condition <c>[item.chr.age] &gt; 5</c>, constraint <c>[app.advance] &gt;= 30</c>.
/// </summary>
public sealed record EligibilityRule(string Code, string Name, string? Condition, string Constraint, string Message);
