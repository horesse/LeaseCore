namespace LeaseCore.Contracts.Contracts;

/// <summary>
/// SRC-1, SRC-2: query (Wolverine mediator) for what the contract register indexes in Elasticsearch. With
/// <paramref name="Ids"/> it returns those contracts; without, the page of contracts after <paramref name="AfterId"/>
/// for a full rebuild. A system query: it reads every contract regardless of the caller's unit (ORG-6 filters the
/// register itself by the path in the document).
/// </summary>
public sealed record GetContractSearchDocuments(IReadOnlyList<long>? Ids, long AfterId = 0, int Take = 500);

public sealed record ContractSearchDocuments(IReadOnlyList<ContractSearchDocument> Contracts);

/// <param name="Status">CTR-7 status name, e.g. <c>Signed</c>.</param>
/// <param name="Compliance">PER-6 status name of the client.</param>
/// <param name="ManagerId">Who concluded the contract (the <c>sub</c> of the token).</param>
/// <param name="OwnerUnitPath">ORG-6: the ltree path of the owning unit, e.g. <c>1.2.5</c>.</param>
/// <param name="PartnerIds">ORG-8: partners that see the contract.</param>
/// <param name="Characteristics">SRC-2: the characteristics of the items of the current revision, sensitive ones left out (ORG-9).</param>
public sealed record ContractSearchDocument(
    long Id,
    string Number,
    string Status,
    string Compliance,
    DateOnly SignedOn,
    long ProductId,
    string ProductName,
    long ClientId,
    string ClientName,
    string? ClientUnp,
    long ApplicationId,
    string ApplicationNumber,
    string Currency,
    decimal Cost,
    decimal Financed,
    int TermMonths,
    string? ManagerId,
    string? ManagerName,
    long OwnerUnitId,
    string OwnerUnitPath,
    IReadOnlyList<long> PartnerIds,
    IReadOnlyList<string> AssetTypes,
    IReadOnlyList<SearchCharacteristic> Characteristics);

/// <summary>SRC-2: one characteristic value of an item in typed fields; exactly one of them is set.</summary>
/// <param name="Item">The item's position in the contract, from 0.</param>
/// <param name="Str">String value.</param>
/// <param name="Num">Integer, decimal and money values.</param>
/// <param name="Ref">Dictionary codes (one for a dictionary, several for a multi-dictionary).</param>
/// <param name="Display">The dictionary names, for the full-text search.</param>
public sealed record SearchCharacteristic(
    int Item, string Code, string? Str, decimal? Num, bool? Bool, DateOnly? Date, IReadOnlyList<string>? Ref, string? Display);
