using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using LeaseCore.Documents;
using LeaseCore.Infrastructure.Web;
using LeaseCore.SharedKernel.Masking;

namespace LeaseCore.UnitTests.Documents;

/// <summary>SRC-4 with ORG-9: a register file masks what the JSON answer masks, for the same reader.</summary>
public sealed class XlsxExportTests
{
    public enum Status
    {
        Approved = 1,
    }

    public sealed record Row(string Name, [property: Sensitive] string Document, [property: Sensitive] Status Status, [property: Sensitive(When = "Private")] string? Phone, bool Private);

    private static readonly XlsxExport<Row> Export = new XlsxExport<Row>()
        .Column("Имя", r => r.Name)
        .Column("Документ", r => r.Document)
        .Column("Статус", r => r.Status, s => s == Status.Approved ? "одобрен" : "?")
        .Column("Телефон", r => r.Phone);

    private static readonly Row[] Rows = [new("Иванов", "MP1234567", Status.Approved, "+375291234567", Private: true), new("Петров", "MP7654321", Status.Approved, "+375447654321", Private: false)];

    [Fact]
    public void Reader_without_pii_read_gets_the_same_masks_as_in_json()
    {
        var cells = Cells(Export.Render(Rows, canReadSensitive: false, "Лица"));

        Assert.Equal(["Иванов", "MP *****67", "***", "+3 *****67"], cells[1]);
        Assert.Equal(["Петров", "MP *****21", "***", "+375447654321"], cells[2]);
    }

    [Fact]
    public void Reader_with_pii_read_gets_the_values()
    {
        var cells = Cells(Export.Render(Rows, canReadSensitive: true, "Лица"));

        Assert.Equal(["Иванов", "MP1234567", "одобрен", "+375291234567"], cells[1]);
    }

    [Fact]
    public void Column_computed_from_a_sensitive_field_is_refused()
    {
        var error = Assert.Throws<InvalidOperationException>(() => new XlsxExport<Row>().Column("Документ", r => r.Name + r.Document));

        Assert.Contains("Row.Document is sensitive", error.Message, StringComparison.Ordinal);
    }

    private static List<List<string>> Cells(byte[] bytes)
    {
        using var workbook = SpreadsheetDocument.Open(new MemoryStream(bytes), false);
        return workbook.WorkbookPart!.WorksheetParts.Single().Worksheet!.Descendants<DocumentFormat.OpenXml.Spreadsheet.Row>()
            .Select(r => r.Elements<Cell>().Select(c => c.InlineString?.InnerText ?? c.CellValue?.Text ?? string.Empty).ToList())
            .ToList();
    }
}
