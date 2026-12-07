using System.Text.Json.Nodes;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Revisions;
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

/// <param name="KindName">CTR-3: «Изменение графика»…</param>
/// <param name="Basis">The ground of a supplementary agreement.</param>
public sealed record RevisionSummaryDto(
    long Id, int Number, RevisionKind Kind, string KindName, DateOnly SignedOn, DateTimeOffset SignedAt, DateOnly EffectiveFrom, string? SignedByName, string? Basis)
{
    public static RevisionSummaryDto From(Revision r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return new(r.Id, r.Number, r.Kind, RevisionKinds.Name(r.Kind), r.SignedOn, r.SignedAt, r.EffectiveFrom, r.SignedByName, r.Basis);
    }

    public static RevisionSummaryDto From(RevisionHeader r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return new(r.Id, r.Number, r.Kind, RevisionKinds.Name(r.Kind), r.SignedOn, r.SignedAt, r.EffectiveFrom, r.SignedByName, r.Basis);
    }
}

/// <summary>CTR-6: the open draft of a supplementary agreement, for the contract card.</summary>
public sealed record DraftSummaryDto(int Number, RevisionKind Kind, string KindName, int Version, DateTimeOffset CreatedAt, string? CreatedByName);

/// <param name="Version">Optimistic lock, also sent as the <c>ETag</c> header; send it back as <c>If-Match</c>.</param>
/// <param name="Revision">CTR-5: the revision in force today.</param>
/// <param name="Schedule">SCH-4: the schedule of <paramref name="Revision"/>.</param>
/// <param name="Draft">CTR-6: the open draft of a supplementary agreement, if any.</param>
/// <param name="Actions">ORG-20: what the caller may do with the contract now; the web app shows these buttons only.</param>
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
    DraftSummaryDto? Draft,
    DateTimeOffset ConcludedAt,
    string? ConcludedByName,
    long OwnerUnitId,
    IReadOnlyList<ContractAction> Actions)
{
    public static ContractDto From(Contract c, Revision current) => new(
        c.Id,
        c.Number,
        c.SignedOn,
        c.Status,
        c.DocumentVersion,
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
        RevisionSummaryDto.From(current),
        current.Snapshot,
        current.Schedule,
        c.Revisions.OrderBy(r => r.Number).Select(RevisionSummaryDto.From).ToList(),
        c.Draft is not { } draft ? null : new DraftSummaryDto(draft.Number, draft.Kind, RevisionKinds.Name(draft.Kind), draft.LastVersion, draft.CreatedAt, draft.CreatedByName),
        c.ConcludedAt,
        c.ConcludedByName,
        c.OwnerUnitId,
        []);

    /// <summary>What the caller may see of the contract, see <see cref="SnapshotView.For"/>.</summary>
    public ContractDto For(bool canReadSensitive, bool isPartner) => this with { Snapshot = SnapshotView.For(Snapshot, canReadSensitive, isPartner) };
}

/// <summary>ORG-20: a step the caller may take on a contract; each is one endpoint.</summary>
public enum ContractAction
{
    /// <summary>The asset is handed over (CTR-7).</summary>
    Activate,
    Complete,
    BuyOut,
    Terminate,

    /// <summary>Open or work on the draft of a supplementary agreement (CTR-6).</summary>
    Revise,
}

/// <param name="SignedOn">The date on the paper; the contract date. Today when omitted.</param>
public sealed record ConcludeContractRequest(long ApplicationId, DateOnly? SignedOn);

public sealed record ConcludeContractBatchRequest(
    long ApplicationId, DateOnly? SignedOn, IReadOnlyList<Conclusion.ContractGroup> Groups);

/// <param name="Date">The business date of the step: handover, completion, buyout, termination. Today when omitted.</param>
/// <param name="Comment">Required to terminate.</param>
public sealed record ContractActionRequest(DateOnly? Date, string? Comment);

/// <summary>ORG-9, ORG-10: a revision snapshot as the caller may see it.</summary>
public static class SnapshotView
{
    /// <summary>
    /// ORG-9 masks the values of sensitive characteristics (by the flag the revision copied at signing) without
    /// <c>pii.read</c>; ORG-10 leaves internal files out for a partner. Static sensitive fields (documents,
    /// contacts…) are masked by the serializer.
    /// </summary>
    public static RevisionSnapshot For(RevisionSnapshot snapshot, bool canReadSensitive, bool isPartner)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!canReadSensitive)
        {
            snapshot = snapshot with { Items = snapshot.Items.Select(MaskItem).ToList(), Leaseback = null, Collateral = null };
        }

        if (isPartner)
        {
            snapshot = snapshot with { Files = snapshot.Files.Where(f => !f.Internal).ToList(), Leaseback = null, Collateral = null };
        }

        return snapshot;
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
}
