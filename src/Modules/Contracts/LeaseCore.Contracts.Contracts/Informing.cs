using LeaseCore.Products.Contracts;

namespace LeaseCore.Contracts.Contracts;

/// <summary>
/// Informing: query (Wolverine mediator) for what a letter to the client may say about contracts and what its conditions
/// read. A system query: Informing writes on events and on a schedule, with no caller; the letter's journal is scoped by
/// <see cref="InformingContract.OwnerUnitPath"/>.
/// </summary>
/// <param name="Numbers">Contracts by number as well (the check of a subscription on a contract the user types in).</param>
public sealed record GetInformingContracts(IReadOnlyList<long> Ids, IReadOnlyList<string>? Numbers = null);

public sealed record InformingContracts(IReadOnlyList<InformingContract> Contracts);

/// <param name="Status">CTR-7 status name, e.g. <c>Active</c>.</param>
/// <param name="RevisionNumber">The number of the latest signed revision; 1 for the contract as concluded.</param>
/// <param name="ManagerName">Who concluded the contract.</param>
public sealed record InformingContract(
    long Id,
    string Number,
    string Status,
    DateOnly SignedOn,
    long ProductId,
    string ProductName,
    long ClientId,
    string ClientName,
    string? ClientUnp,
    string Currency,
    decimal Cost,
    decimal Advance,
    decimal Financed,
    int TermMonths,
    int RevisionNumber,
    string? ManagerName,
    string OwnerUnitPath);

/// <summary>
/// Informing: query (Wolverine mediator) for a contract document as a letter attaches it: printed with the template the
/// «Документы» tab would use (DOC-1–3), unmasked because it goes to the client the contract is with, and not added to
/// the contract's printed documents. Fails with the reason when the document cannot be printed (no template, no
/// supplementary agreement).
/// </summary>
public sealed record RenderContractDocument(long ContractId, DocumentType Type);

/// <param name="Content">The docx file.</param>
public sealed record RenderedContractDocument(string FileName, byte[] Content);
