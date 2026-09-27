using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using LeaseCore.Documents;

namespace LeaseCore.UnitTests.Documents;

/// <summary>SRC-4: a register as a worksheet: text as text, amounts and dates as numbers Excel can sum and filter.</summary>
public sealed class XlsxTableTests
{
    [Fact]
    public void Header_row_is_frozen_and_values_keep_their_types()
    {
        var bytes = XlsxTable.Render(
            "Платежи: сентябрь/2026",
            [new("Дата", XlsxFormat.Date), new("Плательщик"), new("Сумма", XlsxFormat.Money), new("Срок", XlsxFormat.Integer), new("Пусто")],
            [[new DateOnly(2026, 9, 27), "ООО «Агро»", 1234.5m, 36, null]]);

        using var workbook = SpreadsheetDocument.Open(new MemoryStream(bytes), false);
        var sheet = workbook.WorkbookPart!.WorksheetParts.Single().Worksheet!;
        var rows = sheet.Descendants<Row>().ToList();
        var data = rows[1].Elements<Cell>().ToList();

        Assert.Equal("Платежи  сентябрь 2026", workbook.WorkbookPart.Workbook!.Descendants<Sheet>().Single().Name!.Value);
        Assert.Equal("ДатаПлательщикСуммаСрокПусто", rows[0].InnerText);
        Assert.Equal(new DateTime(2026, 9, 27).ToOADate().ToString(System.Globalization.CultureInfo.InvariantCulture), data[0].CellValue!.Text);
        Assert.Equal("ООО «Агро»", data[1].InlineString!.InnerText);
        Assert.Equal("1234.5", data[2].CellValue!.Text);
        Assert.Equal("36", data[3].CellValue!.Text);
        Assert.Null(data[4].CellValue);
        Assert.Equal("A1:E2", sheet.Descendants<AutoFilter>().Single().Reference!.Value);
        Assert.Equal(PaneStateValues.Frozen, sheet.Descendants<Pane>().Single().State!.Value);
    }

    [Fact]
    public void Row_with_a_missing_value_is_refused()
    {
        Assert.Throws<ArgumentException>(() => XlsxTable.Render("Лист", [new("А"), new("Б")], [["только одно"]]));
    }

    [Theory]
    [InlineData(1, "A")]
    [InlineData(26, "Z")]
    [InlineData(27, "AA")]
    [InlineData(703, "AAA")]
    public void Column_names_follow_excel(int number, string name) => Assert.Equal(name, XlsxTable.ColumnName(number));
}
