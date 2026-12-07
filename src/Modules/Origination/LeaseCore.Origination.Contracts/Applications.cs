using System.Text.Json.Nodes;
using LeaseCore.Products.Contracts;
using LeaseCore.SharedKernel.Scoping;

namespace LeaseCore.Origination.Contracts;

/// <summary>APP-5 statuses of an application, as other modules see them.</summary>
public enum ApplicationState
{
    Draft = 1,
    UnderReview,
    Approved,
    Rejected,
    Contracted,
    Withdrawn,
    Expired,
}

/// <summary>
/// CTR-1: query (Wolverine mediator) for an application to conclude a contract from: the whole document with the
/// product version it is bound to (APP-1) and its owner unit, which the contract inherits (ORG-3). Answers
/// <c>null</c> when the application does not exist or <paramref name="Viewer"/> does not see it (ORG-4).
/// </summary>
public sealed record GetApplicationForContract(long ApplicationId, Viewer Viewer);

/// <param name="Date">The application date: product terms and dictionary values of the application are taken on it.</param>
/// <param name="ClientId">With <see cref="Terms"/> and <see cref="Items"/>, filled only for an approved or contracted application: its document passed the full check (APP-4).</param>
/// <param name="Extra">Additional fields keyed by characteristic code (PRD-2).</param>
/// <param name="PartnerIds">ORG-8: the partners who see the application; the contract inherits them.</param>
public sealed record ApplicationForContract(
    long Id,
    string Number,
    DateOnly Date,
    ApplicationState Status,
    long ProductId,
    long ProductVersionId,
    long? ClientId,
    IReadOnlyList<ApplicationItemData> Items,
    ApplicationTermsData? Terms,
    IReadOnlyList<ApplicationParticipantData> Participants,
    IReadOnlyList<ApplicationFileData> Files,
    JsonObject? Extra,
    long OwnerUnitId,
    string OwnerUnitPath,
    IReadOnlyList<long> PartnerIds,
    LeasebackDetails? Leaseback = null,
    IReadOnlyList<PledgedAsset>? Collateral = null,
    long? CreatedByPartnerId = null);

public enum LeasebackBasis { BookValue = 1, MarketDiscount, AgreedPrice }

public sealed record LeasebackValuation(
    int ItemIndex, string? InventoryNumber, decimal? BookValue, decimal? MarketValue, string? Valuer,
    DateOnly? ValuedOn, LeasebackBasis Basis, decimal? MarketPercent);

public sealed record LeasebackDetails(
    IReadOnlyList<LeasebackValuation>? Valuations, long? OwnershipFileId, long? EncumbranceFileId,
    bool ApprovalRequired, long? ApprovalFileId);

public sealed record PledgedAsset(
    string Name, string? Identifier, decimal? Value, string? Currency, long? DocumentFileId);

/// <param name="Characteristics">Values keyed by characteristic code (CHR-4 shapes).</param>
public sealed record ApplicationItemData(
    long AssetTypeId, long SchemaVersionId, decimal Cost, long? SupplierId, JsonObject? Characteristics,
    decimal? ManufacturerSubsidy = null, string? SubsidyBasis = null,
    decimal? PurchasePrice = null, string? PurchaseCurrency = null, decimal? PurchaseExchangeRate = null);

public sealed record ApplicationTermsData(
    string Currency, int TermMonths, decimal AdvancePercent, ScheduleType ScheduleType, int PaymentDay, bool BynSettlement = false,
    decimal? MonthlyInsurancePremium = null);

/// <param name="Role"><c>Guarantor</c>, <c>CoLessee</c> or <c>Agent</c>.</param>
public sealed record ApplicationParticipantData(string Role, long PartyId);

/// <param name="Internal">ORG-10: for staff only.</param>
public sealed record ApplicationFileData(long FileId, string Name, bool Internal);

/// <summary>
/// Design P3: the partners register's «Заявлений за 30 дн.» column, applications dated <paramref name="Since"/> or later
/// that each partner takes part in (ORG-8), as <paramref name="Viewer"/> sees them (ORG-4).
/// </summary>
public sealed record GetPartnerApplicationCounts(IReadOnlyList<long> PartnerIds, DateOnly Since, Viewer Viewer);

/// <param name="Applications">By partner id; a partner without applications is left out.</param>
public sealed record PartnerApplicationCounts(IReadOnlyDictionary<long, int> Applications);
