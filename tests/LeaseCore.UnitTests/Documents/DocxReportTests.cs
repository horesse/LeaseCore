using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using LeaseCore.Documents;

namespace LeaseCore.UnitTests.Documents;

/// <summary>PAY-11: a document built in code opens in Word with its title, table and two signature blocks.</summary>
public sealed class DocxReportTests
{
    [Fact]
    public void Report_renders_title_text_table_and_signatures()
    {
        var bytes = DocxReport.Render(new Report(
            "Акт сверки",
            ["за период"],
            new ReportTable(["Дата", "Сумма"], [2000, 2000], [[new("01.02.2026"), new("1 000,00", Number: true)]]),
            ["Итого"],
            [["Лизингодатель"], ["Клиент"]]));

        using var word = WordprocessingDocument.Open(new MemoryStream(bytes), false);
        var body = word.MainDocumentPart!.Document!.Body!;
        var tables = body.Elements<Table>().ToList();

        Assert.StartsWith("Акт сверкиза период", body.InnerText, StringComparison.Ordinal);
        Assert.Equal(2, tables.Count);
        Assert.Equal(2, tables[0].Elements<TableRow>().Count());
        Assert.Equal("ЛизингодательКлиент", tables[1].InnerText);
    }
}
