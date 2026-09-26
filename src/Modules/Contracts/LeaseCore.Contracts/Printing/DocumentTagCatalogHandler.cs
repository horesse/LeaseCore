using LeaseCore.Catalog.Contracts;
using LeaseCore.Contracts.Contracts;
using Wolverine;

namespace LeaseCore.Contracts.Printing;

/// <summary>DOC-2: Wolverine handler of the tag catalog query; the characteristics come from Catalog.</summary>
public static class DocumentTagCatalogHandler
{
    public static async Task<DocumentTagCatalog> Handle(GetDocumentTagCatalog query, IMessageBus bus, CancellationToken ct)
    {
        var characteristics = await bus.InvokeAsync<CharacteristicsInfo>(new GetAllCharacteristics(), ct);
        return new DocumentTagCatalog(DocumentTags.Catalog(query.Type, characteristics.Characteristics).Select(DocumentTags.ToContract).ToList());
    }
}
