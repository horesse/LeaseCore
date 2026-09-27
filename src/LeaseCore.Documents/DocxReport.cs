using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace LeaseCore.Documents;

/// <summary>A cell of a <see cref="ReportTable"/>; numbers are right-aligned.</summary>
public sealed record ReportCell(string Text, bool Number = false, bool Bold = false);

/// <param name="Widths">Column widths in twentieths of a point; the page is about 9 600 wide.</param>
public sealed record ReportTable(IReadOnlyList<string> Headers, IReadOnlyList<int> Widths, IReadOnlyList<IReadOnlyList<ReportCell>> Rows);

/// <summary>A document the system writes itself, not from a user's template: a title, text, a table and signatures.</summary>
/// <param name="Before">Paragraphs above the table.</param>
/// <param name="After">Paragraphs below it.</param>
/// <param name="Signatures">Two signature blocks side by side, each a few lines.</param>
public sealed record Report(
    string Title,
    IReadOnlyList<string> Before,
    ReportTable Table,
    IReadOnlyList<string> After,
    IReadOnlyList<IReadOnlyList<string>> Signatures);

/// <summary>
/// PAY-11: a docx built in code for forms that have no template of their own (the reconciliation act): A4, Times New
/// Roman 11, a bordered table with a bold header. The same bytes go through PDF conversion like any printed document.
/// </summary>
public static class DocxReport
{
    private const string Font = "Times New Roman";

    public static byte[] Render(Report report)
    {
        ArgumentNullException.ThrowIfNull(report);
        using var stream = new MemoryStream();
        using (var document = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            var main = document.AddMainDocumentPart();
            var body = new Body();
            body.Append(Paragraph(report.Title, bold: true, size: 28, center: true));
            foreach (var line in report.Before)
            {
                body.Append(Paragraph(line));
            }

            body.Append(Table(report.Table));
            foreach (var line in report.After)
            {
                body.Append(Paragraph(line));
            }

            if (report.Signatures.Count > 0)
            {
                body.Append(Signatures(report.Signatures));
            }

            body.Append(new SectionProperties(
                new PageSize { Width = 11906U, Height = 16838U },
                new PageMargin { Top = 1134, Bottom = 1134, Left = 1134U, Right = 850U, Header = 709U, Footer = 709U }));
            main.Document = new Document(body);
            main.Document.Save();
        }

        return stream.ToArray();
    }

    private static Paragraph Paragraph(string text, bool bold = false, int size = 22, bool center = false, bool right = false)
    {
        var properties = new ParagraphProperties(new SpacingBetweenLines { After = "120" });
        if (center || right)
        {
            properties.Append(new Justification { Val = center ? JustificationValues.Center : JustificationValues.Right });
        }

        return new Paragraph(properties, Run(text, bold, size));
    }

    private static Run Run(string text, bool bold, int size)
    {
        var properties = new RunProperties(new RunFonts { Ascii = Font, HighAnsi = Font, ComplexScript = Font }, new FontSize { Val = size.ToString(System.Globalization.CultureInfo.InvariantCulture) });
        if (bold)
        {
            properties.Append(new Bold());
        }

        return new Run(properties, new Text(text) { Space = SpaceProcessingModeValues.Preserve });
    }

    private static Table Table(ReportTable table)
    {
        var border = new TableBorders(
            new TopBorder { Val = BorderValues.Single, Size = 4 },
            new BottomBorder { Val = BorderValues.Single, Size = 4 },
            new LeftBorder { Val = BorderValues.Single, Size = 4 },
            new RightBorder { Val = BorderValues.Single, Size = 4 },
            new InsideHorizontalBorder { Val = BorderValues.Single, Size = 4 },
            new InsideVerticalBorder { Val = BorderValues.Single, Size = 4 });
        var result = new Table(new TableProperties(border, new TableLayout { Type = TableLayoutValues.Fixed }));
        result.Append(new TableGrid(table.Widths.Select(w => new GridColumn { Width = w.ToString(System.Globalization.CultureInfo.InvariantCulture) })));
        result.Append(Row(table.Headers.Select(h => new ReportCell(h, Bold: true)).ToList(), table.Widths, header: true));
        foreach (var row in table.Rows)
        {
            result.Append(Row(row, table.Widths, header: false));
        }

        return result;
    }

    private static TableRow Row(IReadOnlyList<ReportCell> cells, IReadOnlyList<int> widths, bool header)
    {
        var row = new TableRow();
        if (header)
        {
            row.Append(new TableRowProperties(new TableHeader()));
        }

        for (var i = 0; i < cells.Count; i++)
        {
            var cell = cells[i];
            row.Append(new TableCell(
                new TableCellProperties(new TableCellWidth { Width = widths[i].ToString(System.Globalization.CultureInfo.InvariantCulture), Type = TableWidthUnitValues.Dxa }),
                new Paragraph(
                    new ParagraphProperties(
                        new SpacingBetweenLines { After = "0" },
                        new Justification { Val = header ? JustificationValues.Center : cell.Number ? JustificationValues.Right : JustificationValues.Left }),
                    Run(cell.Text, cell.Bold, 20))));
        }

        return row;
    }

    /// <summary>Signature blocks side by side in a borderless table.</summary>
    private static Table Signatures(IReadOnlyList<IReadOnlyList<string>> blocks)
    {
        var width = 9600 / blocks.Count;
        var table = new Table(new TableProperties(new TableLayout { Type = TableLayoutValues.Fixed }));
        table.Append(new TableGrid(blocks.Select(_ => new GridColumn { Width = width.ToString(System.Globalization.CultureInfo.InvariantCulture) })));
        var row = new TableRow();
        foreach (var block in blocks)
        {
            var cell = new TableCell(new TableCellProperties(new TableCellWidth { Width = width.ToString(System.Globalization.CultureInfo.InvariantCulture), Type = TableWidthUnitValues.Dxa }));
            cell.Append(new Paragraph(new ParagraphProperties(new SpacingBetweenLines { Before = "360", After = "0" })));
            cell.Append(block.Select(line => Paragraph(line)));
            row.Append(cell);
        }

        table.Append(row);
        return table;
    }
}
