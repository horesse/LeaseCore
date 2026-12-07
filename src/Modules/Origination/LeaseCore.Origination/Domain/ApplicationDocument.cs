using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LeaseCore.Products.Contracts;
using LeaseCore.Origination.Contracts;

namespace LeaseCore.Origination.Domain;

/// <summary>APP-2 roles of a participant besides the client and the suppliers.</summary>
public enum ParticipantRole
{
    Guarantor = 1,
    CoLessee,
    Agent,
}

// APP-2: the application document. Its shape is the JSON Schema of the product's form (PRD-5), so the frontend
// renders it from the schema and sends it back whole (APP-3). Every field may be empty in a draft (APP-4).

public sealed record ClientRef(long? PartyId);

/// <param name="SchemaVersionId">CHR-3: the asset type schema version the characteristics were filled in by.</param>
/// <param name="Characteristics">Values keyed by characteristic code (CHR-4 shapes).</param>
public sealed record LeaseItem(
    long? AssetTypeId, long? SchemaVersionId, decimal? Cost, long? SupplierId, JsonObject? Characteristics,
    decimal? ManufacturerSubsidy = null, string? SubsidyBasis = null, string? PurchaseCurrency = null,
    decimal? PurchaseExchangeRate = null)
{
    [JsonIgnore]
    public decimal? NetCost => Cost - (ManufacturerSubsidy ?? 0);

    public decimal? CostIn(string? financingCurrency)
    {
        if (string.IsNullOrEmpty(financingCurrency) || NetCost is not { } cost) return null;
        if (PurchaseCurrency is null || PurchaseCurrency == financingCurrency) return cost;
        return PurchaseExchangeRate is > 0 and { } rate ? decimal.Round(cost * rate, 2, MidpointRounding.AwayFromZero) : null;
    }
}

public sealed record LeaseTerms(
    string? Currency, int? TermMonths, decimal? AdvancePercent, ScheduleType? ScheduleType, int? PaymentDay, bool BynSettlement = false,
    decimal? MonthlyInsurancePremium = null);

public sealed record Participant(ParticipantRole? Role, long? PartyId);

/// <summary>A link to a file uploaded to the application separately (APP-3, CMN-2).</summary>
/// <param name="Internal">ORG-10: a file for staff only; partners do not see it. Taken from the upload.</param>
public sealed record FileLink(long FileId, string? Name, bool Internal = false);

public sealed record ApplicationDocument(
    ClientRef? Client,
    IReadOnlyList<LeaseItem>? Items,
    LeaseTerms? Terms,
    IReadOnlyList<Participant>? Participants,
    IReadOnlyList<FileLink>? Files,
    JsonObject? Extra,
    LeasebackDetails? Leaseback = null,
    IReadOnlyList<PledgedAsset>? Collateral = null)
{
    public static readonly ApplicationDocument Empty = new(null, [], null, [], [], null);

    public IReadOnlyList<LeaseItem> ItemList => Items ?? [];

    public IReadOnlyList<Participant> ParticipantList => Participants ?? [];

    public IReadOnlyList<FileLink> FileList => Files ?? [];

    /// <summary>Net purchase cost in the financing currency, once all entered prices can be converted.</summary>
    public decimal? TotalCost
    {
        get
        {
            var costs = ItemList.Where(i => i.Cost.HasValue).Select(i => i.CostIn(Terms?.Currency)).ToList();
            return costs.Count > 0 && costs.All(c => c.HasValue) ? costs.Sum() : null;
        }
    }
}
