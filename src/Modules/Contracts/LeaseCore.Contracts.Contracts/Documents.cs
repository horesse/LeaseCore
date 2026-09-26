using LeaseCore.Products.Contracts;

namespace LeaseCore.Contracts.Contracts;

/// <summary>DOC-2: what a tag puts into a document.</summary>
public enum DocumentTagKind
{
    String = 1,
    Qr,
    Array,
}

/// <summary>
/// DOC-2: query (Wolverine mediator) for the tag catalog of a document type. It is built from the data model of a
/// contract revision, including every characteristic of the catalog as <c>item.chr.&lt;code&gt;</c>; Products checks
/// uploaded templates against it (DOC-3).
/// </summary>
public sealed record GetDocumentTagCatalog(DocumentType Type);

public sealed record DocumentTagCatalog(IReadOnlyList<DocumentTag> Tags);

/// <param name="Group">How the catalog groups tags for the reader.</param>
/// <param name="Array">For an element tag: the code of its table (<c>items</c>).</param>
/// <param name="ElementPrefix">For a table: the prefix of its element tags (<c>item</c>).</param>
/// <param name="Sensitive">ORG-9: printed masked for a user without <c>pii.read</c>.</param>
public sealed record DocumentTag(string Code, string Name, DocumentTagKind Kind, string Group, string? Array, string? ElementPrefix, bool Sensitive);
