using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>SRC-4: reads the first sheet of an exported register as text, the header row first.</summary>
internal static class TestXlsx
{
    public static List<List<string>> Rows(byte[] bytes)
    {
        using var workbook = SpreadsheetDocument.Open(new MemoryStream(bytes), false);
        var sheet = workbook.WorkbookPart!.WorksheetParts.Single().Worksheet!;
        return sheet.Descendants<Row>().Select(r => r.Elements<Cell>().Select(c => c.InlineString?.InnerText ?? c.CellValue?.Text ?? string.Empty).ToList()).ToList();
    }

    /// <summary>A data row as header → value.</summary>
    public static Dictionary<string, string> Record(List<List<string>> rows, int index) =>
        rows[0].Zip(rows[index]).ToDictionary(p => p.First, p => p.Second, StringComparer.Ordinal);
}
