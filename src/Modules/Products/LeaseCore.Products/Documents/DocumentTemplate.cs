using LeaseCore.Products.Contracts;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Products.Documents;

/// <summary>
/// DOC-1: a docx template with <c>{{tag}}</c> placeholders, assigned to a product (or to all products) and a document
/// type for a period <c>[ValidFrom, ValidTo)</c>. Periods of one product and type never overlap (an exclusion
/// constraint in the migration); a template for the product itself wins over one for all products. The file never
/// changes: a new version of a document is a new template that closes the previous one.
/// </summary>
public sealed class DocumentTemplate
{
    private DocumentTemplate()
    {
    }

    public long Id { get; private set; }

    public string Name { get; private set; } = null!;

    public DocumentType Type { get; private set; }

    /// <summary><c>null</c>: the template serves every product that has none of its own.</summary>
    public long? ProductId { get; private set; }

    public DateOnly ValidFrom { get; private set; }

    /// <summary>Exclusive end; <c>null</c> while the template is the latest one.</summary>
    public DateOnly? ValidTo { get; private set; }

    /// <summary>ORG-10: approved for partners, who print no other templates.</summary>
    public bool ForPartner { get; private set; }

    public string FileName { get; private set; } = null!;

    public long Size { get; private set; }

    public string StorageKey { get; private set; } = null!;

    /// <summary>DOC-3: the tags the file uses, as checked at upload.</summary>
    public string[] Tags { get; private set; } = [];

    public DateTimeOffset UploadedAt { get; private set; }

    public string? UploadedBy { get; private set; }

    public string? UploadedByName { get; private set; }

    public static DocumentTemplate Create(
        string name, DocumentType type, long? productId, DateOnly validFrom, bool forPartner, string fileName, long size, IEnumerable<string> tags,
        string? by, string? byName, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new DomainException("Укажите название шаблона.");
        }

        if (!Enum.IsDefined(type))
        {
            throw new DomainException("Неизвестный тип документа.");
        }

        return new DocumentTemplate
        {
            Name = name.Trim(),
            Type = type,
            ProductId = productId,
            ValidFrom = validFrom,
            ForPartner = forPartner,
            FileName = fileName,
            Size = size,
            StorageKey = $"products/templates/{Guid.NewGuid():N}.docx",
            Tags = tags.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(),
            UploadedAt = now,
            UploadedBy = by,
            UploadedByName = byName,
        };
    }

    public bool IsInForceOn(DateOnly date) => ValidFrom <= date && (ValidTo is null || date < ValidTo);

    /// <summary>Ends the period before <paramref name="on"/>: the template is in force until the day before.</summary>
    public void CloseOn(DateOnly on)
    {
        if (on <= ValidFrom)
        {
            throw new ConflictException($"Шаблон «{Name}» действует с {ValidFrom:dd.MM.yyyy}: закрыть его раньше этой даты нельзя.");
        }

        ValidTo = on;
    }

    public void Update(string name, bool forPartner)
    {
        Name = string.IsNullOrWhiteSpace(name) ? throw new DomainException("Укажите название шаблона.") : name.Trim();
        ForPartner = forPartner;
    }

    public DocumentTemplateRef ToRef() => new(Id, Name, Type, ProductId, ValidFrom, ValidTo, StorageKey, ForPartner);
}
