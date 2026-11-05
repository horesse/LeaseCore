using System.Globalization;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace LeaseCore.Documents;

/// <summary>How an <see cref="XlsxTable"/> column shows its values.</summary>
public enum XlsxFormat
{
    Text,

    /// <summary>A whole number.</summary>
    Integer,

    /// <summary>Two decimals with thousands separators: an amount of money.</summary>
    Money,

    /// <summary>dd.mm.yyyy; the value is a <see cref="DateOnly"/>.</summary>
    Date,

    /// <summary>dd.mm.yyyy hh:mm in the moment's own offset; the value is a <see cref="DateTimeOffset"/>.</summary>
    DateTime,
}

/// <param name="Width">In characters, as Excel counts them.</param>
public sealed record XlsxColumn(string Header, XlsxFormat Format = XlsxFormat.Text, double Width = 16);

/// <summary>
/// SRC-4: a register as one worksheet: a bold header row that stays on screen, an autofilter, numbers and dates as
/// real cells (a sum in Excel works), text as inline strings. Values are <see cref="string"/>, <see cref="decimal"/>,
/// <see cref="int"/>, <see cref="long"/>, <see cref="DateOnly"/>, <see cref="DateTimeOffset"/> or <c>null</c> for an
/// empty cell; anything else is written as its invariant text.
/// </summary>
public static class XlsxTable
{
    public const string ContentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    // Style indexes of the stylesheet below.
    private const uint HeaderStyle = 1;
    private const uint IntegerStyle = 2;
    private const uint MoneyStyle = 3;
    private const uint DateStyle = 4;
    private const uint DateTimeStyle = 5;

    public static byte[] Render(string sheetName, IReadOnlyList<XlsxColumn> columns, IEnumerable<IReadOnlyList<object?>> rows)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sheetName);
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(rows);
        using var stream = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook))
        {
            var workbook = document.AddWorkbookPart();
            workbook.Workbook = new Workbook();
            var styles = workbook.AddNewPart<WorkbookStylesPart>();
            styles.Stylesheet = Stylesheet();

            var data = new SheetData();
            data.Append(new Row(columns.Select(c => Text(c.Header, HeaderStyle))) { RowIndex = 1U });
            var index = 1U;
            foreach (var values in rows)
            {
                if (values.Count != columns.Count)
                {
                    throw new ArgumentException($"Строка {index} содержит {values.Count} значений вместо {columns.Count}.", nameof(rows));
                }

                index++;
                data.Append(new Row(columns.Select((c, i) => Cell(values[i], c.Format))) { RowIndex = index });
            }

            var sheet = workbook.AddNewPart<WorksheetPart>();
            var last = $"{ColumnName(columns.Count)}{Math.Max(index, 1U)}";
            sheet.Worksheet = new Worksheet(
                new SheetViews(new SheetView(new Pane
                {
                    VerticalSplit = 1D,
                    TopLeftCell = "A2",
                    ActivePane = PaneValues.BottomLeft,
                    State = PaneStateValues.Frozen,
                })
                { WorkbookViewId = 0U }),
                new Columns(columns.Select((c, i) => new Column { Min = (uint)i + 1, Max = (uint)i + 1, Width = c.Width, CustomWidth = true })),
                data,
                new AutoFilter { Reference = $"A1:{last}" });

            workbook.Workbook.Append(new Sheets(new Sheet { Id = workbook.GetIdOfPart(sheet), SheetId = 1U, Name = SheetName(sheetName) }));
            workbook.Workbook.Append(new DefinedNames(new DefinedName($"'{SheetName(sheetName)}'!$A$1:${ColumnName(columns.Count)}${Math.Max(index, 1U)}")
            {
                Name = "_xlnm._FilterDatabase",
                LocalSheetId = 0U,
                Hidden = true,
            }));
            workbook.Workbook.Save();
        }

        return stream.ToArray();
    }

    private static Cell Cell(object? value, XlsxFormat format) => value switch
    {
        null => new Cell(),
        string text => Text(text, 0),
        DateOnly date => Number(date.ToDateTime(TimeOnly.MinValue).ToOADate(), DateStyle),
        DateTimeOffset moment => Number(moment.DateTime.ToOADate(), DateTimeStyle),
        decimal amount => Number(amount, format == XlsxFormat.Integer ? IntegerStyle : MoneyStyle),
        int or long => Number(Convert.ToDecimal(value, CultureInfo.InvariantCulture), format == XlsxFormat.Money ? MoneyStyle : IntegerStyle),
        _ => Text(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty, 0),
    };

    private static Cell Text(string text, uint style) => new(new InlineString(new Text(text) { Space = SpaceProcessingModeValues.Preserve }))
    {
        DataType = CellValues.InlineString,
        StyleIndex = style == 0 ? null : style,
    };

    private static Cell Number(decimal value, uint style) => new(new CellValue(value)) { StyleIndex = style };

    private static Cell Number(double value, uint style) => new(new CellValue(value)) { StyleIndex = style };

    /// <summary>1 → A, 27 → AA.</summary>
    internal static string ColumnName(int number)
    {
        var name = string.Empty;
        while (number > 0)
        {
            var rest = (number - 1) % 26;
            name = (char)('A' + rest) + name;
            number = (number - 1) / 26;
        }

        return name;
    }

    /// <summary>Excel refuses a sheet name over 31 characters or with any of <c>[]:*?/\</c>.</summary>
    private static string SheetName(string name)
    {
        var clean = string.Concat(name.Select(c => "[]:*?/\\".Contains(c, StringComparison.Ordinal) ? ' ' : c)).Trim();
        return clean.Length > 31 ? clean[..31] : clean;
    }

    private static Stylesheet Stylesheet() => new(
        new NumberingFormats(
            new NumberingFormat { NumberFormatId = 164U, FormatCode = "dd.mm.yyyy" },
            new NumberingFormat { NumberFormatId = 165U, FormatCode = "dd.mm.yyyy hh:mm" })
        { Count = 2U },
        new Fonts(
            new Font(new FontSize { Val = 11D }, new FontName { Val = "Calibri" }),
            new Font(new Bold(), new FontSize { Val = 11D }, new FontName { Val = "Calibri" }))
        { Count = 2U },
        new Fills(new Fill(new PatternFill { PatternType = PatternValues.None }), new Fill(new PatternFill { PatternType = PatternValues.Gray125 })) { Count = 2U },
        new Borders(new Border()) { Count = 1U },
        new CellStyleFormats(new CellFormat()) { Count = 1U },
        new CellFormats(
            new CellFormat(),
            new CellFormat { FontId = 1U, ApplyFont = true },
            new CellFormat { NumberFormatId = 3U, ApplyNumberFormat = true },
            new CellFormat { NumberFormatId = 4U, ApplyNumberFormat = true },
            new CellFormat { NumberFormatId = 164U, ApplyNumberFormat = true },
            new CellFormat { NumberFormatId = 165U, ApplyNumberFormat = true })
        { Count = 6U });
}
