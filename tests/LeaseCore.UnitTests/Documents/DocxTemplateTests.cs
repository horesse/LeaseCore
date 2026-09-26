using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using LeaseCore.Documents;

namespace LeaseCore.UnitTests.Documents;

public sealed class DocxTemplateTests
{
    private static readonly TagDefinition[] Catalog =
    [
        new("contract.number", "Номер договора", TagKind.String, "Договор"),
        new("client.name", "Клиент", TagKind.String, "Клиент"),
        new("qr.contract", "QR", TagKind.Qr, "Договор"),
        new("items", "Предметы", TagKind.Array, "Предметы", ElementPrefix: "item"),
        new("item.cost", "Стоимость", TagKind.String, "Предметы", Array: "items"),
        new("item.chr.color", "Цвет", TagKind.String, "Предметы", Array: "items"),
        new("schedule", "График", TagKind.Array, "График", ElementPrefix: "payment"),
        new("payment.total", "Сумма", TagKind.String, "График", Array: "schedule"),
    ];

    [Fact]
    public void Tag_split_across_runs_is_found_and_replaced()
    {
        var docx = Build(body => body.Append(new Paragraph(Run("Договор {{contr"), Run("act.num"), Run("ber}} от 01.01"))));
        var data = new DocumentData();
        data.Values["contract.number"] = "АГРО-2026-000017";

        var scan = DocxTemplate.Scan(new MemoryStream(docx));
        var text = Text(DocxTemplate.Render(new MemoryStream(docx), data));

        Assert.Equal(["contract.number"], scan.Codes);
        Assert.Equal("Договор АГРО-2026-000017 от 01.01", text.Single());
    }

    [Fact]
    public void Row_with_element_tags_repeats_for_every_element_and_goes_when_there_is_none()
    {
        var docx = Build(body =>
        {
            body.Append(Table(["Стоимость", "Цвет"], ["{{item.cost}}", "{{item.chr.color}}"]));
            body.Append(Table(["Сумма"], ["{{payment.total}}"]));
        });
        var data = new DocumentData();
        data.Arrays["item"] = [Row(("item.cost", "85 000,00"), ("item.chr.color", "Зелёный")), Row(("item.cost", "70 000,00"), ("item.chr.color", null))];
        data.Arrays["payment"] = [];

        using var result = WordprocessingDocument.Open(new MemoryStream(DocxTemplate.Render(new MemoryStream(docx), data)), false);
        var tables = result.MainDocumentPart!.Document!.Body!.Elements<Table>().ToList();

        Assert.Equal(["Стоимость|Цвет", "85 000,00|Зелёный", "70 000,00|"], tables[0].Elements<TableRow>().Select(RowText));
        Assert.Equal(["Сумма"], tables[1].Elements<TableRow>().Select(RowText));
    }

    [Fact]
    public void Paragraph_with_only_a_qr_tag_becomes_an_image()
    {
        var docx = Build(body => body.Append(new Paragraph(Run("{{qr.contract}}"))));
        var data = new DocumentData();
        data.Qr["qr.contract"] = "АГРО-2026-000017;2026-09-26;190000001";

        using var result = WordprocessingDocument.Open(new MemoryStream(DocxTemplate.Render(new MemoryStream(docx), data)), false);

        Assert.Single(result.MainDocumentPart!.ImageParts);
        Assert.Single(result.MainDocumentPart.Document!.Body!.Descendants<Drawing>());
        Assert.DoesNotContain("{{", result.MainDocumentPart.Document.Body.InnerText, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_names_unknown_tags_with_the_closest_catalog_tag()
    {
        var scan = Scan(body => body.Append(new Paragraph(Run("{{contract.numbr}} {{client.name}}"))));

        var problem = Assert.Single(TagCheck.Check(scan, Catalog));

        Assert.Equal(("contract.numbr", "contract.number"), (problem.Tag, problem.Suggestion));
    }

    [Fact]
    public void Check_rejects_element_tags_outside_a_table_and_two_arrays_in_one_row()
    {
        var outside = Scan(body => body.Append(new Paragraph(Run("{{item.cost}}"))));
        var mixed = Scan(body => body.Append(Table(["a", "b"], ["{{item.cost}}", "{{payment.total}}"])));

        Assert.Contains(TagCheck.Check(outside, Catalog), p => p.Tag == "item.cost");
        Assert.NotEmpty(TagCheck.Check(mixed, Catalog));
    }

    [Fact]
    public void Check_rejects_a_qr_tag_that_shares_its_paragraph()
    {
        var scan = Scan(body => body.Append(new Paragraph(Run("QR: {{qr.contract}}"))));

        Assert.Contains(TagCheck.Check(scan, Catalog), p => p.Tag == "qr.contract");
    }

    [Fact]
    public void Unclosed_tag_is_a_syntax_problem()
    {
        var scan = Scan(body => body.Append(new Paragraph(Run("Договор {{contract.number"))));

        Assert.NotEmpty(scan.SyntaxProblems);
        Assert.NotEmpty(TagCheck.Check(scan, Catalog));
    }

    [Fact]
    public void A_file_that_is_not_docx_is_rejected()
    {
        Assert.Throws<InvalidDataException>(() => DocxTemplate.Scan(new MemoryStream("%PDF-1.7"u8.ToArray())));
    }

    private static TemplateScan Scan(Action<Body> fill) => DocxTemplate.Scan(new MemoryStream(Build(fill)));

    private static IReadOnlyDictionary<string, string?> Row(params (string Key, string? Value)[] values) =>
        values.ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal);

    private static Run Run(string text) => new(new Text(text) { Space = SpaceProcessingModeValues.Preserve });

    private static Table Table(string[] header, string[] row) =>
        new(new TableRow(header.Select(Cell)), new TableRow(row.Select(Cell)));

    private static TableCell Cell(string text) => new(new Paragraph(Run(text)));

    private static string RowText(TableRow row) => string.Join('|', row.Elements<TableCell>().Select(c => c.InnerText));

    private static byte[] Build(Action<Body> fill)
    {
        using var stream = new MemoryStream();
        using (var document = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            var body = new Body();
            fill(body);
            document.AddMainDocumentPart().Document = new Document(body);
        }

        return stream.ToArray();
    }

    private static List<string> Text(byte[] docx)
    {
        using var document = WordprocessingDocument.Open(new MemoryStream(docx), false);
        return document.MainDocumentPart!.Document!.Body!.Elements<Paragraph>().Select(p => p.InnerText).ToList();
    }
}
