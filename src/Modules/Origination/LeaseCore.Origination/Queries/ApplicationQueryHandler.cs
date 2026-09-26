using LeaseCore.Origination.Contracts;
using LeaseCore.Origination.Domain;
using LeaseCore.Origination.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Origination.Queries;

/// <summary>Wolverine handlers for the cross-module application queries.</summary>
public static class ApplicationQueryHandler
{
    /// <summary>CTR-1: the application a contract is concluded from, with the caller's visibility (ORG-4).</summary>
    public static async Task<ApplicationForContract?> Handle(GetApplicationForContract query, OriginationDbContext db, CancellationToken ct)
    {
        db.ViewAs(query.ViewerUnitId, new LTree(query.ViewerUnitPath));
        var application = await db.Applications.AsNoTracking().SingleOrDefaultAsync(a => a.Id == query.ApplicationId, ct);
        return application is null ? null : ToContractData(application);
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
                    .Select(i => new ApplicationItemData(i.AssetTypeId!.Value, i.SchemaVersionId!.Value, i.Cost!.Value, i.SupplierId, i.Characteristics))
                    .ToList()
                : [],
            complete && terms is not null
                ? new ApplicationTermsData(terms.Currency!, terms.TermMonths!.Value, terms.AdvancePercent!.Value, terms.ScheduleType!.Value, terms.PaymentDay!.Value)
                : null,
            document.ParticipantList
                .Where(p => p.Role is not null && p.PartyId is not null)
                .Select(p => new ApplicationParticipantData(p.Role!.Value.ToString(), p.PartyId!.Value))
                .ToList(),
            document.FileList.Select(f => new ApplicationFileData(f.FileId, f.Name ?? string.Empty)).ToList(),
            document.Extra,
            a.OwnerUnitId,
            a.OwnerUnitPath.ToString());
    }
}
