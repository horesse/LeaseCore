using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace LeaseCore.DemoSeed;

/// <summary>
/// A short contract template with the tags of the catalog (DOC-2): the parties, the items as a table with the given
/// characteristics as columns, a QR code.
/// </summary>
internal static class ContractTemplate
{
    public static byte[] Create(IReadOnlyList<(string Header, string Code)> characteristics)
    {
        using var stream = new MemoryStream();
        using (var document = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            var main = document.AddMainDocumentPart();
            var body = new Body();
            foreach (var text in new[]
                     {
                         "ДОГОВОР ФИНАНСОВОЙ АРЕНДЫ (ЛИЗИНГА) № {{contract.number}}",
                         "г. Минск, {{contract.date}}",
                         "Лизингополучатель: {{client.name}}, УНП {{client.unp}}.",
                         "Предметы лизинга:",
                     })
            {
                body.Append(Paragraph(text));
            }

            body.Append(new Table(
                new TableRow([Cell("№"), Cell("Вид"), .. characteristics.Select(c => Cell(c.Header)), Cell("Стоимость")]),
                new TableRow([Cell("{{item.number}}"), Cell("{{item.assetType}}"), .. characteristics.Select(c => Cell($"{{{{item.chr.{c.Code}}}}}")), Cell("{{item.cost}}")])));
            body.Append(Paragraph("{{qr.contract}}"));
            main.Document = new Document(body);
        }

        return stream.ToArray();
    }

    public static byte[] Example(string title, string paragraph)
    {
        using var stream = new MemoryStream();
        using (var document = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            document.AddMainDocumentPart().Document = new Document(new Body(
                Paragraph(Path.GetFileNameWithoutExtension(title)),
                Paragraph("Учебный образец. Вымышленные сведения."),
                Paragraph(paragraph)));
        }

        return stream.ToArray();
    }

    private static Paragraph Paragraph(string text) => new(new Run(new Text(text) { Space = SpaceProcessingModeValues.Preserve }));

    private static TableCell Cell(string text) => new(Paragraph(text));
}
