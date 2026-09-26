using System.Text.RegularExpressions;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using QRCoder;
using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using PIC = DocumentFormat.OpenXml.Drawing.Pictures;

namespace LeaseCore.Documents;

/// <summary>
/// DOC-1–3: a docx template with <c>{{tag}}</c> placeholders. Word splits text into runs wherever formatting, spell
/// checking or an edit history says so, so a tag typed in one go may lie across several runs: before a tag is read or
/// replaced, the runs it spans are glued into its first run, and the runs around it keep their formatting.
/// </summary>
public static partial class DocxTemplate
{
    /// <summary>DOC-3: every tag of the template with where it stands, plus unclosed braces.</summary>
    public static TemplateScan Scan(Stream template)
    {
        ArgumentNullException.ThrowIfNull(template);
        using var document = Open(template, editable: false, out _);
        var tags = new List<TagOccurrence>();
        var problems = new List<TagProblem>();

        var body = document.MainDocumentPart?.Document?.Body ?? throw new InvalidDataException("В файле нет текста документа.");
        var tables = body.Descendants<Table>().ToList();
        var paragraphIndex = 0;
        foreach (var paragraph in body.Descendants<Paragraph>())
        {
            paragraphIndex++;
            var row = paragraph.Ancestors<TableRow>().FirstOrDefault();
            (int Table, int Row)? position = null;
            string where;
            if (row?.Ancestors<Table>().FirstOrDefault() is { } table)
            {
                position = (tables.IndexOf(table) + 1, table.Elements<TableRow>().ToList().IndexOf(row) + 1);
                where = $"таблица {position.Value.Table}, строка {position.Value.Row}";
            }
            else
            {
                where = $"абзац {paragraphIndex}";
            }

            Read(paragraph, where, position, tags, problems);
        }

        foreach (var part in HeaderFooterParts(document))
        {
            foreach (var paragraph in part.RootElement?.Descendants<Paragraph>() ?? [])
            {
                Read(paragraph, "колонтитул", null, tags, problems);
            }
        }

        return new TemplateScan(tags, problems);
    }

    /// <summary>
    /// DOC-2: the document with every tag replaced. A table row holding element tags of an array repeats for every
    /// element (and disappears when there is none); a paragraph holding only a QR tag becomes the QR code; a tag
    /// without a value becomes empty text. Check the template against the catalog first (DOC-3).
    /// </summary>
    public static byte[] Render(Stream template, DocumentData data)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(data);
        var document = Open(template, editable: true, out var copy);
        using (copy)
        {
            using (document)
            {
                var main = document.MainDocumentPart!;
                var body = main.Document!.Body!;

                foreach (var row in body.Descendants<TableRow>().ToList())
                {
                    ExpandRow(row, data);
                }

                foreach (var paragraph in body.Descendants<Paragraph>().ToList())
                {
                    if (QrTag(paragraph, data) is { } payload)
                    {
                        ReplaceWithQr(main, paragraph, payload);
                    }
                    else
                    {
                        Replace(paragraph, code => data.Values.GetValueOrDefault(code));
                    }
                }

                foreach (var part in HeaderFooterParts(document))
                {
                    foreach (var paragraph in part.RootElement?.Descendants<Paragraph>().ToList() ?? [])
                    {
                        Replace(paragraph, code => data.Values.GetValueOrDefault(code));
                    }
                }

                main.Document.Save();
            }

            return copy.ToArray();
        }
    }

    private static WordprocessingDocument Open(Stream template, bool editable, out MemoryStream copy)
    {
        copy = new MemoryStream();
        template.CopyTo(copy);
        copy.Position = 0;
        try
        {
            return WordprocessingDocument.Open(copy, editable);
        }
        catch (Exception e) when (e is OpenXmlPackageException or InvalidDataException or FileFormatException)
        {
            copy.Dispose();
            throw new InvalidDataException("Файл не открывается как документ Word (docx).", e);
        }
    }

    private static IEnumerable<OpenXmlPart> HeaderFooterParts(WordprocessingDocument document) =>
        (document.MainDocumentPart?.HeaderParts.Cast<OpenXmlPart>() ?? []).Concat(document.MainDocumentPart?.FooterParts ?? []);

    private static void Read(Paragraph paragraph, string where, (int, int)? row, List<TagOccurrence> tags, List<TagProblem> problems)
    {
        var text = string.Concat(paragraph.Descendants<Text>().Select(t => t.Text));
        if (!text.Contains("{{", StringComparison.Ordinal) && !text.Contains("}}", StringComparison.Ordinal))
        {
            return;
        }

        var matches = TagPattern().Matches(text);
        foreach (Match match in matches)
        {
            tags.Add(new TagOccurrence(match.Groups[1].Value, where, row, matches.Count == 1 && text.Trim() == match.Value));
        }

        var rest = TagPattern().Replace(text, string.Empty);
        if (rest.Contains("{{", StringComparison.Ordinal) || rest.Contains("}}", StringComparison.Ordinal))
        {
            var start = Math.Max(0, rest.IndexOf("{{", StringComparison.Ordinal));
            var fragment = rest[start..Math.Min(rest.Length, start + 30)];
            problems.Add(new TagProblem(null, $"Незакрытый или пустой тег «{fragment}» ({where}): тег пишется как {{{{код}}}}"));
        }
    }

    /// <summary>Glues the runs every tag spans and replaces the tag with its value, keeping the first run's formatting.</summary>
    private static void Replace(Paragraph paragraph, Func<string, string?> value)
    {
        var texts = paragraph.Descendants<Text>().ToList();
        var full = string.Concat(texts.Select(t => t.Text));
        var matches = TagPattern().Matches(full);
        if (matches.Count == 0)
        {
            return;
        }

        var starts = new int[texts.Count];
        for (int i = 0, offset = 0; i < texts.Count; i++)
        {
            starts[i] = offset;
            offset += texts[i].Text.Length;
        }

        // Right to left, so the offsets of the tags still to replace stay valid.
        for (var m = matches.Count - 1; m >= 0; m--)
        {
            var match = matches[m];
            var end = match.Index + match.Length;
            var first = Locate(starts, texts, match.Index);
            var last = Locate(starts, texts, end - 1);
            var replacement = value(match.Groups[1].Value) ?? string.Empty;

            var head = texts[first].Text[..(match.Index - starts[first])];
            var tail = texts[last].Text[(end - starts[last])..];
            if (first == last)
            {
                texts[first].Text = head + replacement + tail;
            }
            else
            {
                texts[first].Text = head + replacement;
                for (var i = first + 1; i < last; i++)
                {
                    texts[i].Text = string.Empty;
                }

                texts[last].Text = tail;
            }

            texts[first].Space = SpaceProcessingModeValues.Preserve;
            texts[last].Space = SpaceProcessingModeValues.Preserve;
        }
    }

    private static int Locate(int[] starts, List<Text> texts, int position)
    {
        for (var i = texts.Count - 1; i >= 0; i--)
        {
            if (starts[i] <= position && texts[i].Text.Length > 0)
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>A row with element tags of one array becomes one row per element.</summary>
    private static void ExpandRow(TableRow row, DocumentData data)
    {
        if (row.Parent is null)
        {
            return;
        }

        var text = string.Concat(row.Descendants<Text>().Select(t => t.Text));
        var prefix = TagPattern().Matches(text)
            .Select(m => m.Groups[1].Value)
            .Select(code => code.Split('.')[0])
            .FirstOrDefault(data.Arrays.ContainsKey);
        if (prefix is null)
        {
            return;
        }

        foreach (var element in data.Arrays[prefix])
        {
            var copy = (TableRow)row.CloneNode(true);
            foreach (var paragraph in copy.Descendants<Paragraph>().ToList())
            {
                Replace(paragraph, code => element.TryGetValue(code, out var v) ? v : data.Values.GetValueOrDefault(code));
            }

            row.InsertBeforeSelf(copy);
        }

        row.Remove();
    }

    private static string? QrTag(Paragraph paragraph, DocumentData data)
    {
        var text = string.Concat(paragraph.Descendants<Text>().Select(t => t.Text)).Trim();
        var match = TagPattern().Match(text);
        return match.Success && match.Value == text && data.Qr.TryGetValue(match.Groups[1].Value, out var payload) ? payload : null;
    }

    private static void ReplaceWithQr(MainDocumentPart main, Paragraph paragraph, string payload)
    {
        using var generator = new QRCodeGenerator();
        using var code = generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(code).GetGraphic(8);

        var image = main.AddImagePart(ImagePartType.Png);
        using (var stream = new MemoryStream(png))
        {
            image.FeedData(stream);
        }

        var properties = paragraph.ParagraphProperties?.CloneNode(true);
        paragraph.RemoveAllChildren();
        if (properties is not null)
        {
            paragraph.AppendChild(properties);
        }

        paragraph.AppendChild(new Run(Picture(main.GetIdOfPart(image), NextPictureId(main))));
    }

    private static uint NextPictureId(MainDocumentPart main) =>
        (uint)(main.Document?.Descendants<DW.DocProperties>().Select(p => (int)(p.Id?.Value ?? 0)).DefaultIfEmpty(0).Max() ?? 0) + 1;

    /// <summary>An inline 3×3 cm picture.</summary>
    private static Drawing Picture(string relationshipId, uint id)
    {
        const long size = 1080000L; // EMU: 3 cm
        return new Drawing(
            new DW.Inline(
                new DW.Extent { Cx = size, Cy = size },
                new DW.EffectExtent { LeftEdge = 0L, TopEdge = 0L, RightEdge = 0L, BottomEdge = 0L },
                new DW.DocProperties { Id = id, Name = $"QR {id}" },
                new DW.NonVisualGraphicFrameDrawingProperties(new A.GraphicFrameLocks { NoChangeAspect = true }),
                new A.Graphic(
                    new A.GraphicData(
                        new PIC.Picture(
                            new PIC.NonVisualPictureProperties(
                                new PIC.NonVisualDrawingProperties { Id = 0U, Name = $"qr{id}.png" },
                                new PIC.NonVisualPictureDrawingProperties()),
                            new PIC.BlipFill(
                                new A.Blip { Embed = relationshipId },
                                new A.Stretch(new A.FillRectangle())),
                            new PIC.ShapeProperties(
                                new A.Transform2D(new A.Offset { X = 0L, Y = 0L }, new A.Extents { Cx = size, Cy = size }),
                                new A.PresetGeometry(new A.AdjustValueList()) { Preset = A.ShapeTypeValues.Rectangle })))
                    { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" }))
            {
                DistanceFromTop = 0U,
                DistanceFromBottom = 0U,
                DistanceFromLeft = 0U,
                DistanceFromRight = 0U,
            });
    }

    /// <summary><c>{{code}}</c>: letters, digits, «_», «-» and dots, spaces inside the braces allowed.</summary>
    [GeneratedRegex(@"\{\{\s*([A-Za-z][A-Za-z0-9_\-]*(?:\.[A-Za-z0-9_\-]+)*)\s*\}\}")]
    private static partial Regex TagPattern();
}
