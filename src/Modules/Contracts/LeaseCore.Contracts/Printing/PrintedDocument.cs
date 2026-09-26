using LeaseCore.Infrastructure.Auditing;
using LeaseCore.Products.Contracts;

namespace LeaseCore.Contracts.Printing;

/// <summary>
/// DOC-3: a document printed from a contract revision and kept in the file storage, so the list on the contract's
/// «Документы» tab shows what was handed out, from which revision and template, by whom. The contract owns it: it is
/// read through the contract, so the contract's visibility applies (ORG-4).
/// </summary>
public sealed class PrintedDocument : IAuditedPart
{
    Type IAuditedPart.AuditRootType => typeof(Domain.Contract);

    long IAuditedPart.AuditRootId => ContractId;

    private PrintedDocument()
    {
    }

    public long Id { get; private set; }

    public long ContractId { get; private set; }

    public long RevisionId { get; private set; }

    public int RevisionNumber { get; private set; }

    public DocumentType Type { get; private set; }

    public long TemplateId { get; private set; }

    public string TemplateName { get; private set; } = null!;

    /// <summary>ORG-10: printed from a template approved for partners.</summary>
    public bool ForPartner { get; private set; }

    /// <summary>ORG-9: printed by a user without <c>pii.read</c>, so sensitive values in it are masked.</summary>
    public bool Masked { get; private set; }

    public string FileName { get; private set; } = null!;

    public long Size { get; private set; }

    public string StorageKey { get; private set; } = null!;

    public DateTimeOffset PrintedAt { get; private set; }

    public string? PrintedBy { get; private set; }

    public string? PrintedByName { get; private set; }

    /// <summary>ORG-10: a partner sees only masked documents printed from templates approved for partners.</summary>
    public bool VisibleToPartner => ForPartner && Masked;

    public static PrintedDocument Create(
        long contractId, long revisionId, int revisionNumber, DocumentType type, DocumentTemplateRef template, bool masked, string fileName, long size,
        string? by, string? byName, DateTimeOffset now) => new()
    {
        ContractId = contractId,
        RevisionId = revisionId,
        RevisionNumber = revisionNumber,
        Type = type,
        TemplateId = template.Id,
        TemplateName = template.Name,
        ForPartner = template.ForPartner,
        Masked = masked,
        FileName = fileName,
        Size = size,
        StorageKey = $"contracts/{contractId}/documents/{Guid.NewGuid():N}.docx",
        PrintedAt = now,
        PrintedBy = by,
        PrintedByName = byName,
    };
}
