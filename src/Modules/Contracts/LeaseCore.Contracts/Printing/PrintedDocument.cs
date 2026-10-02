using LeaseCore.Contracts.Domain.Events;
using LeaseCore.Products.Contracts;

namespace LeaseCore.Contracts.Printing;

/// <summary>
/// DOC-3: a document printed from a contract revision and kept in the file storage, so the list on the contract's
/// «Документы» tab shows what was handed out, from which revision and template, by whom. The contract owns it: it is
/// read through the contract, so the contract's visibility applies (ORG-4). A document projected from
/// <see cref="DocumentPrinted"/> (docs/marten.md).
/// </summary>
public sealed class PrintedDocument
{
    public long Id { get; init; }

    public long ContractId { get; init; }

    public long RevisionId { get; init; }

    public int RevisionNumber { get; init; }

    public DocumentType Type { get; init; }

    public long TemplateId { get; init; }

    public string TemplateName { get; init; } = null!;

    /// <summary>ORG-10: printed from a template approved for partners.</summary>
    public bool ForPartner { get; init; }

    /// <summary>ORG-9: printed by a user without <c>pii.read</c>, so sensitive values in it are masked.</summary>
    public bool Masked { get; init; }

    public string FileName { get; init; } = null!;

    public long Size { get; init; }

    public string StorageKey { get; init; } = null!;

    public DateTimeOffset PrintedAt { get; init; }

    public string? PrintedBy { get; init; }

    public string? PrintedByName { get; init; }

    /// <summary>ORG-10: a partner sees only masked documents printed from templates approved for partners.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool VisibleToPartner => ForPartner && Masked;

    public static string StorageKeyFor(long contractId) => $"contracts/{contractId}/documents/{Guid.NewGuid():N}.docx";

    public static PrintedDocument From(long contractId, DocumentPrinted e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return new()
        {
            Id = e.DocumentId,
            ContractId = contractId,
            RevisionId = e.RevisionId,
            RevisionNumber = e.RevisionNumber,
            Type = e.Type,
            TemplateId = e.TemplateId,
            TemplateName = e.TemplateName,
            ForPartner = e.ForPartner,
            Masked = e.Masked,
            FileName = e.FileName,
            Size = e.Size,
            StorageKey = e.StorageKey,
            PrintedAt = e.At,
            PrintedBy = e.By.Subject,
            PrintedByName = e.By.Name,
        };
    }
}
