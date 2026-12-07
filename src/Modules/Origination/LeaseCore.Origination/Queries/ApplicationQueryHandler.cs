using LeaseCore.Infrastructure.EventSourcing;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Origination.Contracts;
using LeaseCore.Origination.Domain;
using Marten;
using Wolverine.Attributes;
using Wolverine.Marten;

namespace LeaseCore.Origination.Queries;

/// <summary>Wolverine handlers for the cross-module application queries.</summary>
[NonTransactional]
[MartenStore(typeof(IOriginationStore))]
public static class ApplicationQueryHandler
{
    /// <summary>CTR-1: the application a contract is concluded from, with the caller's visibility (ORG-4).</summary>
    public static async Task<ApplicationForContract?> Handle(GetApplicationForContract query, IQuerySession session, UnitScope scope, CancellationToken ct)
    {
        scope.Set(query.Viewer);
        var application = await session.LoadAsync<Application>(ModuleEventStore.StreamKey(query.ApplicationId), ct);
        return application is null || !scope.Sees(application) ? null : ToContractData(application);
    }

    /// <summary>Design P3: recent applications per partner for the partners register (ORG-4).</summary>
    public static async Task<PartnerApplicationCounts> Handle(GetPartnerApplicationCounts query, IQuerySession session, UnitScope scope, CancellationToken ct)
    {
        scope.Set(query.Viewer);
        var wanted = query.PartnerIds.ToHashSet();
        var partners = await session.Query<Application>().VisibleTo(scope).Where(a => a.Date >= query.Since).Select(a => a.PartnerIds).ToListAsync(ct);
        return new PartnerApplicationCounts(partners
            .SelectMany(ids => ids.Distinct())
            .Where(wanted.Contains)
            .GroupBy(id => id)
            .ToDictionary(g => g.Key, g => g.Count()));
    }

    internal static ApplicationForContract ToContractData(Application a)
    {
        var document = a.Document;
        var complete = a.Status is ApplicationStatus.Approved or ApplicationStatus.Contracted;
        var terms = document.Terms;
        return new ApplicationForContract(
            a.Id,
            a.Number,
            a.Date,
            (ApplicationState)a.Status,
            a.ProductId,
            a.ProductVersionId,
            complete ? document.Client?.PartyId : null,
            complete
                ? document.ItemList
                    .Select(i => new ApplicationItemData(i.AssetTypeId!.Value, i.SchemaVersionId!.Value, i.CostIn(terms!.Currency)!.Value,
                        document.Leaseback is null ? i.SupplierId : document.Client?.PartyId, i.Characteristics, i.ManufacturerSubsidy, i.SubsidyBasis,
                        i.Cost, i.PurchaseCurrency ?? terms.Currency, i.PurchaseExchangeRate))
                    .ToList()
                : [],
            complete && terms is not null
                ? new ApplicationTermsData(terms.Currency!, terms.TermMonths!.Value, terms.AdvancePercent!.Value, terms.ScheduleType!.Value, terms.PaymentDay!.Value,
                    terms.BynSettlement, terms.MonthlyInsurancePremium)
                : null,
            document.ParticipantList
                .Where(p => p.Role is not null && p.PartyId is not null)
                .Select(p => new ApplicationParticipantData(p.Role!.Value.ToString(), p.PartyId!.Value))
                .ToList(),
            document.FileList.Select(f => new ApplicationFileData(f.FileId, f.Name ?? string.Empty, f.Internal)).ToList(),
            document.Extra,
            a.OwnerUnitId,
            a.OwnerUnitPath,
            a.PartnerIds,
            document.Leaseback,
            document.Collateral,
            a.CreatedByPartnerId);
    }
}
