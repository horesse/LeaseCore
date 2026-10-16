using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Domain.Events;
using LeaseCore.Contracts.Revisions;
using LeaseCore.Documents;
using LeaseCore.Infrastructure.EventSourcing;
using LeaseCore.Infrastructure.Files;
using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.Platform.Contracts;
using LeaseCore.Products.Contracts;
using LeaseCore.SharedKernel.Errors;
using Marten;
using Wolverine;

namespace LeaseCore.Contracts.Printing;

/// <summary>A document the contract's «Документы» tab offers to print, with the template in force for it.</summary>
/// <param name="Reason">Why it cannot be printed now; <c>null</c> when it can.</param>
public sealed record PrintableDocument(DocumentType Type, string Name, long? RevisionId, int? RevisionNumber, PrintTemplateDto? Template, string? Reason);

/// <param name="AllProducts">A template for all products rather than for this product.</param>
public sealed record PrintTemplateDto(long Id, string Name, DateOnly ValidFrom, DateOnly? ValidTo, bool AllProducts, bool ForPartner);

public sealed record PrintedDocumentDto(
    long Id, DocumentType Type, string Name, int RevisionNumber, string TemplateName, string FileName, long Size, bool Masked, DateTimeOffset PrintedAt, string? PrintedByName)
{
    public static PrintedDocumentDto From(PrintedDocument d) =>
        new(d.Id, d.Type, ContractPrinting.Describe(d.Type), d.RevisionNumber, d.TemplateName, d.FileName, d.Size, d.Masked, d.PrintedAt, d.PrintedByName);
}

public sealed record ContractDocumentsDto(IReadOnlyList<PrintableDocument> Available, IReadOnlyList<PrintedDocumentDto> Printed);

/// <summary>Who prints: ORG-9 masks sensitive tags without <c>pii.read</c>, ORG-10 limits a partner to approved templates.</summary>
public sealed record PrintingCaller(string? Subject, string? Name, bool CanReadSensitive, bool IsPartner);

/// <summary>
/// DOC-1–3: prints a contract revision with the template assigned to the contract's product for the document type on
/// the revision's signing date, so a reprint gives the same document as the first print (E4). The template's tags
/// are checked against the catalog once more before printing, because a characteristic may have gone since the
/// upload; the printed file is kept in the storage next to its record.
/// </summary>
public sealed class ContractPrinting(IMessageBus bus, IFileStorage storage, TenantUsage usage, TimeProvider clock)
{
    public static string Describe(DocumentType type) => type switch
    {
        DocumentType.Contract => "Договор лизинга",
        DocumentType.SupplementaryAgreement => "Допсоглашение",
        _ => "График платежей",
    };

    public async Task<ContractDocumentsDto> ListAsync(IQuerySession session, Contract contract, PrintingCaller caller, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(contract);
        var revisions = contract.Revisions;
        var available = new List<PrintableDocument>();
        foreach (var type in Enum.GetValues<DocumentType>())
        {
            var revision = RevisionFor(type, revisions);
            if (revision is null)
            {
                available.Add(new PrintableDocument(type, Describe(type), null, null, null, "У договора нет допсоглашений."));
                continue;
            }

            var template = await TemplateAsync(contract, type, revision, ct);
            var reason = template is null
                ? $"Нет шаблона для продукта на {revision.SignedOn:dd.MM.yyyy}."
                : caller.IsPartner && !template.ForPartner ? "Шаблон не утверждён для партнёров." : null;
            available.Add(new PrintableDocument(
                type,
                Describe(type),
                revision.Id,
                revision.Number,
                template is null || (caller.IsPartner && !template.ForPartner)
                    ? null
                    : new PrintTemplateDto(template.Id, template.Name, template.ValidFrom, template.ValidTo, template.ProductId is null, template.ForPartner),
                reason));
        }

        var printed = await session.Query<PrintedDocument>().Where(d => d.ContractId == contract.Id).OrderByDescending(d => d.Id).ToListAsync(ct);
        return new ContractDocumentsDto(
            available,
            printed.Where(d => !caller.IsPartner || d.VisibleToPartner).Select(PrintedDocumentDto.From).ToList());
    }

    /// <summary>
    /// DOC-3: renders the document, stores the file and appends <see cref="DocumentPrinted"/> to the contract's stream;
    /// the file is stored first, and removed again when the event does not commit.
    /// </summary>
    public async Task<PrintedDocument> PrintAsync(IDocumentSession session, Contract contract, DocumentType type, PrintingCaller caller, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(contract);

        // The prints of a month are an overage on a paid plan, a limit on the trial.
        await usage.EnsureRoomAsync(QuotaResources.Prints, 1, ct);
        var (revision, template, fileName, bytes) = await RenderAsync(session, contract, type, caller.CanReadSensitive, caller.IsPartner, ct);
        var printed = new DocumentPrinted(
            await session.NextIdAsync(ContractsModule.DocumentIds, ct), revision.Id, revision.Number, type, template.Id, template.Name, template.ForPartner,
            !caller.CanReadSensitive, fileName, bytes.Length, PrintedDocument.StorageKeyFor(contract.Id), new Actor(caller.Subject, caller.Name), clock.GetUtcNow());
        using (var stream = new MemoryStream(bytes))
        {
            await storage.PutAsync(printed.StorageKey, stream, FileKinds.ContentType(FileKind.Docx), ct);
        }

        try
        {
            session.Events.Append(contract.StreamKey, printed);
            await session.SaveChangesAsync(ct);
        }
        catch
        {
            await storage.DeleteAsync(printed.StorageKey, CancellationToken.None);
            throw;
        }

        return PrintedDocument.From(contract.Id, printed);
    }

    /// <summary>Informing: the document a letter attaches, rendered as <see cref="PrintAsync"/> would, but kept nowhere.</summary>
    public async Task<RenderedContractDocument> RenderForLetterAsync(IQuerySession session, Contract contract, DocumentType type, CancellationToken ct)
    {
        var (_, _, fileName, bytes) = await RenderAsync(session, contract, type, canReadSensitive: true, isPartner: false, ct);
        return new RenderedContractDocument(fileName, bytes);
    }

    private async Task<(Revision Revision, DocumentTemplateRef Template, string FileName, byte[] Content)> RenderAsync(
        IQuerySession session, Contract contract, DocumentType type, bool canReadSensitive, bool isPartner, CancellationToken ct)
    {
        var header = RevisionFor(type, contract.Revisions) ?? throw new DomainException("У договора нет допсоглашений: печатать нечего.");
        var revision = await session.LoadAsync<Revision>(header.Id, ct)
            ?? throw new InvalidOperationException($"Revision {header.Id} of contract {contract.Id} is missing.");
        var template = await TemplateAsync(contract, type, revision, ct)
            ?? throw new DomainException($"Для продукта «{contract.ProductName}» нет шаблона «{Describe(type)}» на {revision.SignedOn:dd.MM.yyyy}.");
        if (isPartner && !template.ForPartner)
        {
            throw new ForbiddenException("Этот шаблон не утверждён для партнёров.");
        }

        using var content = new MemoryStream();
        await using (var file = await storage.OpenAsync(template.StorageKey, ct))
        {
            await file.CopyToAsync(content, ct);
        }

        // DOC-3: checked at generation too; the catalog may have changed since the template was uploaded.
        var catalog = await CatalogAsync(type, ct);
        content.Position = 0;
        var problems = TagCheck.Check(DocxTemplate.Scan(content), catalog);
        if (problems.Count > 0)
        {
            throw new DomainValidationException(
                $"Шаблон «{template.Name}» не проходит проверку тегов: {string.Join("; ", problems.Select(p => p.Message))}.",
                new Dictionary<string, string[]> { ["template"] = problems.Select(p => p.Message).ToArray() });
        }

        content.Position = 0;
        var today = DateOnly.FromDateTime(clock.GetLocalNow().Date);
        var bytes = DocxTemplate.Render(content, DocumentTags.Data(contract, revision, catalog, canReadSensitive, today));
        var fileName = $"{Describe(type)} {contract.Number}{(revision.Number > 1 ? $" ред. {revision.Number}" : string.Empty)}.docx";
        return (revision, template, fileName, bytes);
    }

    /// <summary>The contract from its first revision, a supplementary agreement from the latest later one, the latest schedule (SCH-4: it keeps the lines before its effective date).</summary>
    private static RevisionHeader? RevisionFor(DocumentType type, IReadOnlyList<RevisionHeader> revisions) => type switch
    {
        DocumentType.Contract => revisions.MinBy(r => r.Number),
        DocumentType.SupplementaryAgreement => revisions.Where(r => r.Kind != RevisionKind.Initial).MaxBy(r => r.Number),
        _ => revisions.Count == 0 ? null : RevisionTimeline.Latest(revisions),
    };

    private async Task<DocumentTemplateRef?> TemplateAsync(Contract contract, DocumentType type, IRevisionDates revision, CancellationToken ct)
    {
        var templates = await bus.InvokeAsync<DocumentTemplates>(new GetDocumentTemplates(contract.ProductId, revision.SignedOn), ct);
        return templates.Templates.FirstOrDefault(t => t.Type == type);
    }

    private async Task<IReadOnlyList<TagDefinition>> CatalogAsync(DocumentType type, CancellationToken ct)
    {
        var catalog = await bus.InvokeAsync<DocumentTagCatalog>(new GetDocumentTagCatalog(type), ct);
        return catalog.Tags
            .Select(t => new TagDefinition(t.Code, t.Name, (TagKind)(int)t.Kind, t.Group, t.Array, t.ElementPrefix, t.Sensitive))
            .ToList();
    }
}
