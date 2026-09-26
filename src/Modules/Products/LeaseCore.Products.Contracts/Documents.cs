namespace LeaseCore.Products.Contracts;

/// <summary>DOC-3: the documents LeaseCore prints from a contract.</summary>
public enum DocumentType
{
    /// <summary>The leasing contract, from its first revision.</summary>
    Contract = 1,

    /// <summary>A supplementary agreement, from a later revision (CTR-3).</summary>
    SupplementaryAgreement,

    /// <summary>The payment schedule of a revision (SCH-4).</summary>
    Schedule,
}

/// <summary>
/// DOC-1: query (Wolverine mediator) for the templates in force on <paramref name="OnDate"/> for a product, one per
/// document type: a template assigned to the product itself wins over one for all products.
/// </summary>
public sealed record GetDocumentTemplates(long ProductId, DateOnly OnDate);

public sealed record DocumentTemplates(IReadOnlyList<DocumentTemplateRef> Templates);

/// <param name="StorageKey">Where the docx lies in the file storage (CMN-2).</param>
/// <param name="ForPartner">ORG-10: approved for partners, who print no other templates.</param>
/// <param name="ProductId"><c>null</c> for a template of all products.</param>
public sealed record DocumentTemplateRef(
    long Id, string Name, DocumentType Type, long? ProductId, DateOnly ValidFrom, DateOnly? ValidTo, string StorageKey, bool ForPartner);
