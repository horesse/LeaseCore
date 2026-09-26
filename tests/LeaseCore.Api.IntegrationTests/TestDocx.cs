using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>Builds docx templates for the tests: paragraphs of text and an optional table with a header and one repeating row.</summary>
internal static class TestDocx
{
    public static byte[] Create(IEnumerable<string> paragraphs, IReadOnlyList<string>? tableRow = null)
    {
        using var stream = new MemoryStream();
        using (var document = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            var main = document.AddMainDocumentPart();
            var body = new Body();
            foreach (var text in paragraphs)
            {
                body.Append(new Paragraph(new Run(new Text(text) { Space = SpaceProcessingModeValues.Preserve })));
            }

            if (tableRow is not null)
            {
                body.Append(new Table(
                    new TableRow(tableRow.Select(_ => Cell("—"))),
                    new TableRow(tableRow.Select(Cell))));
            }

            main.Document = new Document(body);
        }

        return stream.ToArray();
    }

    /// <summary>All text of a docx, paragraph by paragraph.</summary>
    public static string Text(byte[] docx)
    {
        using var stream = new MemoryStream(docx);
        using var document = WordprocessingDocument.Open(stream, false);
        return string.Join('\n', document.MainDocumentPart!.Document!.Body!.Descendants<Paragraph>().Select(p => p.InnerText));
    }

    public static MultipartFormDataContent Form(byte[] docx, string fileName = "template.docx")
    {
        var content = new ByteArrayContent(docx);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.wordprocessingml.document");
        return new MultipartFormDataContent { { content, "file", fileName } };
    }

    private static TableCell Cell(string text) => new(new Paragraph(new Run(new Text(text))));
}
