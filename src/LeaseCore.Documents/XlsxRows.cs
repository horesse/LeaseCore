using System.Globalization;
using System.IO.Compression;
using System.Xml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;

namespace LeaseCore.Documents;

public sealed record XlsxImportCell(int Row, string? Value, bool IsText, string? Error = null);

public sealed record XlsxImportColumn(string Address, IReadOnlyList<XlsxImportCell> Cells);

public sealed record XlsxImportSheet(string Name, IReadOnlyList<XlsxImportColumn> Columns);

/// <summary>
/// Design R4, «Загрузить из Excel»: the first worksheet of an xlsx file as rows keyed by the text of the header row.
/// Shared and inline strings come as their text, numbers as invariant text, a cell formatted as a date as yyyy-MM-dd.
/// A file that is not an xlsx is refused with <see cref="InvalidDataException"/>.
/// </summary>
public static class XlsxRows
{
    /// <summary>At most this many data rows are read for a dictionary import.</summary>
    public const int MaxRows = 10_000;

    private const int MaxImportCells = 20_000;
    private const int MaxImportCharacters = 1024;
    private const long MaxExpandedBytes = 24 * 1024 * 1024;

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
            var strings = SharedStrings(book);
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

    /// <summary>Reads populated columns with their Excel row numbers. Formulas use only the saved cell value.</summary>
    public static IReadOnlyList<XlsxImportSheet> ReadColumns(Stream stream, CancellationToken ct = default)
    {
        try
        {
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true))
            {
                var remaining = MaxExpandedBytes;
                foreach (var entry in zip.Entries)
                {
                    if (entry.Length > remaining)
                    {
                        throw new InvalidDataException("Книга Excel слишком велика после распаковки.");
                    }
                    remaining -= entry.Length;
                }
            }
            stream.Position = 0;
            using var document = SpreadsheetDocument.Open(stream, false, new OpenSettings { MaxCharactersInPart = MaxExpandedBytes });
            var book = document.WorkbookPart ?? throw new InvalidDataException("В книге нет листов.");
            var strings = SharedStrings(book);
            var sheets = new List<XlsxImportSheet>();
            var cellCount = 0;
            foreach (var sheet in book.Workbook?.Sheets?.Elements<Sheet>() ?? [])
            {
                ct.ThrowIfCancellationRequested();
                if (sheet.Id?.Value is not { } id || !book.TryGetPartById(id, out var part) || part is not WorksheetPart worksheet)
                {
                    continue;
                }

                var columns = new SortedDictionary<int, List<XlsxImportCell>>();
                var rowNumber = 0;
                foreach (var row in worksheet.Worksheet?.GetFirstChild<SheetData>()?.Elements<Row>() ?? [])
                {
                    ct.ThrowIfCancellationRequested();
                    rowNumber = row.RowIndex is { } index ? checked((int)index.Value) : rowNumber + 1;
                    foreach (var (position, cell) in PositionedCells(row))
                    {
                        var type = cell.DataType?.Value;
                        var value = CellText(cell, strings)?.Trim();
                        var error = type == CellValues.Error ? "Ошибка в ячейке Excel."
                            : cell.CellFormula is not null && cell.CellValue is null ? "У формулы нет сохранённого результата."
                            : value is { Length: > MaxImportCharacters } ? "Значение слишком длинное." : null;
                        if (string.IsNullOrEmpty(value) && error is null)
                        {
                            continue;
                        }
                        if (++cellCount > MaxImportCells)
                        {
                            throw new InvalidDataException("В книге больше 20 000 заполненных ячеек. Оставьте столбцы, которые нужны для импорта.");
                        }
                        if (!columns.TryGetValue(position, out var cells))
                        {
                            columns.Add(position, cells = []);
                        }

                        var isText = type == CellValues.SharedString || type == CellValues.InlineString || type == CellValues.String;
                        cells.Add(new XlsxImportCell(rowNumber, error is null ? value : null, isText, error));
                    }
                }

                if (columns.Count > 0)
                {
                    sheets.Add(new XlsxImportSheet(sheet.Name?.Value ?? "Лист",
                        columns.Select(c => new XlsxImportColumn(XlsxTable.ColumnName(c.Key), c.Value.OrderBy(cell => cell.Row).ToList())).ToList()));
                }
            }

            return sheets.Count > 0 ? sheets : throw new InvalidDataException("В книге Excel нет заполненных ячеек.");
        }
        catch (Exception e) when (e is OpenXmlPackageException or FileFormatException or XmlException or FormatException or OverflowException)
        {
            throw new InvalidDataException("Не удалось прочитать книгу Excel (.xlsx).", e);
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
        foreach (var (position, cell) in PositionedCells(row))
        {
            var raw = cell.CellValue?.Text;
            var value = CellText(cell, strings);

            if (value is not null && cell.DataType is null && cell.StyleIndex?.Value is { } style && dateStyles.Contains(style)
                && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var serial))
            {
                value = DateOnly.FromDateTime(DateTime.FromOADate(serial)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }

            if (!string.IsNullOrWhiteSpace(value))
            {
                cells[XlsxTable.ColumnName(position)] = value.Trim();
            }
        }

        return cells;
    }

    private static List<string> SharedStrings(WorkbookPart book) =>
        book.SharedStringTablePart?.SharedStringTable?.Elements<SharedStringItem>().Select(i => i.InnerText).ToList() ?? [];

    private static string? CellText(Cell cell, List<string> strings)
    {
        var raw = cell.CellValue?.Text;
        var type = cell.DataType?.Value;
        if (type == CellValues.SharedString)
        {
            return int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var i) && i < strings.Count ? strings[i] : null;
        }
        if (type == CellValues.InlineString)
        {
            return cell.InlineString?.InnerText;
        }

        return type == CellValues.Boolean ? (raw == "1" ? "да" : "нет") : raw;
    }

    private static IEnumerable<(int Position, Cell Cell)> PositionedCells(Row row)
    {
        var position = 0;
        foreach (var cell in row.Elements<Cell>())
        {
            position = cell.CellReference?.Value is { Length: > 0 } reference
                ? ColumnNumber(new string(reference.TakeWhile(char.IsLetter).ToArray()))
                : position + 1;
            yield return (position, cell);
        }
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
