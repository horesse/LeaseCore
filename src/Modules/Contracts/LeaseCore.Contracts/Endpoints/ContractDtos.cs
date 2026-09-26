using System.Text.Json.Nodes;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Parties.Contracts;
using LeaseCore.SharedKernel.Masking;

namespace LeaseCore.Contracts.Endpoints;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

public sealed record ContractListItem(
    long Id,
    string Number,
    DateOnly SignedOn,
    ContractStatus Status,
    [property: Sensitive] ClientComplianceStatus Compliance,
    long ProductId,
    string ProductName,
    long ClientId,
    string ClientName,
    long ApplicationId,
    string ApplicationNumber,
    string Currency,
    decimal Cost,
    decimal Financed,
    long OwnerUnitId);

public sealed record RevisionSummaryDto(long Id, int Number, RevisionKind Kind, DateOnly SignedOn, DateTimeOffset SignedAt, DateOnly EffectiveFrom, string? SignedByName);

/// <param name="Version">Optimistic lock, also sent as the <c>ETag</c> header; send it back as <c>If-Match</c>.</param>
/// <param name="Revision">The revision in force: day 8 has only the first one.</param>
/// <param name="Schedule">SCH-4: the schedule of <paramref name="Revision"/>.</param>
public sealed record ContractDto(
    long Id,
    string Number,
    DateOnly SignedOn,
    ContractStatus Status,
    int Version,
    [property: Sensitive] ClientComplianceStatus Compliance,
    long ApplicationId,
    string ApplicationNumber,
    long ProductId,
    string ProductName,
    int ProductVersionNumber,
    long ClientId,
    string ClientName,
    string Currency,
    decimal Cost,
    decimal Financed,
    int TermMonths,
    DateOnly? ActivatedOn,
    DateOnly? ClosedOn,
    IReadOnlyList<ContractStatusChange> History,
    RevisionSummaryDto Revision,
    RevisionSnapshot Snapshot,
    PaymentSchedule Schedule,
    IReadOnlyList<RevisionSummaryDto> Revisions,
    DateTimeOffset ConcludedAt,
    string? ConcludedByName,
    long OwnerUnitId)
{
    public static ContractDto From(Contract c, Revision current, IEnumerable<Revision> revisions) => new(
        c.Id,
        c.Number,
        c.SignedOn,
        c.Status,
        c.Version,
        c.Compliance,
        c.ApplicationId,
        c.ApplicationNumber,
        c.ProductId,
        c.ProductName,
        c.ProductVersionNumber,
        c.ClientId,
        c.ClientName,
        c.Currency,
        c.Cost,
        c.Financed,
        c.TermMonths,
        c.ActivatedOn,
        c.ClosedOn,
        c.History,
        Summary(current),
        current.Snapshot,
        current.Schedule,
        revisions.OrderBy(r => r.Number).Select(Summary).ToList(),
        c.ConcludedAt,
        c.ConcludedByName,
        c.OwnerUnitId);

    /// <summary>
    /// What the caller may see of the contract: ORG-9 masks the values of sensitive characteristics (by the flag the
    /// revision copied at signing) without <c>pii.read</c>; ORG-10 leaves internal files out for a partner. Static
    /// sensitive fields (documents, contacts…) are masked by the serializer.
    /// </summary>
    public ContractDto For(bool canReadSensitive, bool isPartner)
    {
        var snapshot = Snapshot;
        if (!canReadSensitive)
        {
            snapshot = snapshot with { Items = snapshot.Items.Select(MaskItem).ToList() };
        }

        if (isPartner)
        {
            snapshot = snapshot with { Files = snapshot.Files.Where(f => !f.Internal).ToList() };
        }

        return this with { Snapshot = snapshot };
    }

    private static ItemSnapshot MaskItem(ItemSnapshot item)
    {
        var sensitive = item.Characteristics.Where(c => c.Sensitive).Select(c => c.Code).ToHashSet(StringComparer.Ordinal);
        if (sensitive.Count == 0)
        {
            return item;
        }

        var values = (JsonObject)item.Values.DeepClone();
        foreach (var code in sensitive.Where(values.ContainsKey))
        {
            values[code] = Mask.Hidden;
        }

        return item with
        {
            Characteristics = item.Characteristics
                .Select(c => c.Sensitive ? c with { Value = c.Value is null ? null : JsonValue.Create(Mask.Hidden), Display = c.Display is null ? null : Mask.Hidden } : c)
                .ToList(),
            Values = values,
        };
    }

    private static RevisionSummaryDto Summary(Revision r) => new(r.Id, r.Number, r.Kind, r.SignedOn, r.SignedAt, r.EffectiveFrom, r.SignedByName);
}

/// <param name="SignedOn">The date on the paper; the contract date. Today when omitted.</param>
public sealed record ConcludeContractRequest(long ApplicationId, DateOnly? SignedOn);

/// <param name="Date">The business date of the step: handover, completion, buyout, termination. Today when omitted.</param>
/// <param name="Comment">Required to terminate.</param>
public sealed record ContractActionRequest(DateOnly? Date, string? Comment);
