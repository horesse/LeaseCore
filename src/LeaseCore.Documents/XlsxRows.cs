using System.Globalization;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace LeaseCore.Documents;

/// <summary>
/// Design R4, «Загрузить из Excel»: the first worksheet of an xlsx file as rows keyed by the text of the header row.
/// Shared and inline strings come as their text, numbers as invariant text, a cell formatted as a date as yyyy-MM-dd.
/// A file that is not an xlsx is refused with <see cref="InvalidDataException"/>.
/// </summary>
public static class XlsxRows
{
    /// <summary>At most this many rows are read from a file.</summary>
    public const int MaxRows = 10_000;

    public static IReadOnlyList<IReadOnlyDictionary<string, string>> Read(Stream stream)
    {
        SpreadsheetDocument document;
        try
        {
            document = SpreadsheetDocument.Open(stream, false);
        }
        catch (Exception e) when (e is OpenXmlPackageException or FileFormatException or InvalidDataException or IOException)
        {
            throw new InvalidDataException("Файл не похож на книгу Excel (.xlsx).", e);
        }

        using (document)
        {
            var book = document.WorkbookPart ?? throw new InvalidDataException("В книге нет листов.");
            var first = book.Workbook?.Sheets?.Elements<Sheet>().FirstOrDefault() ?? throw new InvalidDataException("В книге нет листов.");
            var sheet = (WorksheetPart)book.GetPartById(first.Id!.Value!);
            var strings = book.SharedStringTablePart?.SharedStringTable?.Elements<SharedStringItem>().Select(i => i.InnerText).ToList() ?? [];
            var dateStyles = DateStyles(book);

            var rows = sheet.Worksheet?.Descendants<Row>().ToList() ?? [];
            if (rows.Count == 0)
            {
                return [];
            }

            var header = Cells(rows[0], strings, dateStyles);
            var result = new List<IReadOnlyDictionary<string, string>>();
            foreach (var row in rows.Skip(1).Take(MaxRows))
            {
                var cells = Cells(row, strings, dateStyles);
                var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var (column, name) in header)
                {
                    if (!string.IsNullOrWhiteSpace(name) && cells.TryGetValue(column, out var value))
                    {
                        values[name.Trim()] = value;
                    }
                }

                result.Add(values);
            }

            return result;
        }
    }

    /// <summary>A date as the import reads it: yyyy-MM-dd from a date cell, or dd.MM.yyyy typed as text.</summary>
    public static DateOnly Date(string text) =>
        DateOnly.TryParseExact(text.Trim(), ["yyyy-MM-dd", "dd.MM.yyyy", "d.M.yyyy"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : throw new FormatException($"Дата «{text}» не распознана: ожидается ДД.ММ.ГГГГ.");

    private static Dictionary<string, string> Cells(Row row, List<string> strings, HashSet<uint> dateStyles)
    {
        var cells = new Dictionary<string, string>(StringComparer.Ordinal);
        var position = 0;
        foreach (var cell in row.Elements<Cell>())
        {
            // A cell without a reference (files written without them) takes the column after the previous one.
            position++;
            var column = cell.CellReference?.Value is { Length: > 0 } reference
                ? new string(reference.TakeWhile(char.IsLetter).ToArray())
                : XlsxTable.ColumnName(position);
            position = ColumnNumber(column);
            var raw = cell.CellValue?.Text;
            var type = cell.DataType?.Value;
            string? value = raw;
            if (type == CellValues.SharedString)
            {
                value = int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var i) && i < strings.Count ? strings[i] : null;
            }
            else if (type == CellValues.InlineString)
            {
                value = cell.InlineString?.InnerText;
            }
            else if (type == CellValues.Boolean)
            {
                value = raw == "1" ? "да" : "нет";
            }

            if (value is not null && cell.DataType is null && cell.StyleIndex?.Value is { } style && dateStyles.Contains(style)
                && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial))
            {
                value = DateOnly.FromDateTime(DateTime.FromOADate(serial)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }

            if (!string.IsNullOrWhiteSpace(value))
            {
                cells[column] = value.Trim();
            }
        }

        return cells;
    }

    private static int ColumnNumber(string column) => column.Aggregate(0, (n, c) => (n * 26) + (char.ToUpperInvariant(c) - 'A' + 1));

    // The cell formats that show a date: the built-in date formats 14–22 and custom ones with a day and a month.
    private static HashSet<uint> DateStyles(WorkbookPart book)
    {
        var styles = new HashSet<uint>();
        var stylesheet = book.WorkbookStylesPart?.Stylesheet;
        if (stylesheet?.CellFormats is null)
        {
            return styles;
        }

        var custom = stylesheet.NumberingFormats?.Elements<NumberingFormat>()
            .Where(f => f.FormatCode?.Value is { } code && code.Contains('d', StringComparison.OrdinalIgnoreCase) && code.Contains('m', StringComparison.OrdinalIgnoreCase))
            .Select(f => f.NumberFormatId!.Value)
            .ToHashSet() ?? [];
        uint index = 0;
        foreach (var format in stylesheet.CellFormats.Elements<CellFormat>())
        {
            var id = format.NumberFormatId?.Value ?? 0;
            if (id is >= 14 and <= 22 || custom.Contains(id))
            {
                styles.Add(index);
            }

            index++;
        }

        return styles;
    }
}
