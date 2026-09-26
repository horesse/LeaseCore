using System.Text.Json.Nodes;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Products.Domain;
using LeaseCore.Products.Forms;
using static LeaseCore.UnitTests.Products.ProductFixtures;

namespace LeaseCore.UnitTests.Products;

/// <summary>PRD-2 form settings and PRD-5 JSON Schema with UI metadata.</summary>
public sealed class FormSchemaTests
{
    private static JsonObject Build(ApplicationForm form)
    {
        var product = Product();
        var version = Draft(product);
        version.Save(AgroTerms(), form, []);
        return FormSchemaBuilder.Build(product, version, [Machinery], [Region]);
    }

    [Fact]
    public void Schema_follows_sections_order_and_requirements()
    {
        var form = new ApplicationForm
        {
            Sections =
            [
                new(FormSection.Terms, 1, true, true),
                new(FormSection.Client, 2, true, true),
                new(FormSection.Items, 3, true, true),
                new(FormSection.Participants, 4, true, true),
                new(FormSection.Files, 5, false, false),
                new(FormSection.Extra, 6, true, false),
            ],
            ExtraFields = [new ExtraField(Region.Id, Region.Code, 1, true, "Прочее")],
        };

        var schema = Build(form);
        var json = schema["jsonSchema"]!;
        var sections = schema["ui"]!["sections"]!.AsArray().Select(s => (string)s!["key"]!).ToList();

        Assert.Equal(["terms", "client", "items", "participants", "extra"], sections);
        Assert.Null(json["properties"]!["files"]);
        Assert.Equal(["terms", "client", "items", "participants", "extra"], json["required"]!.AsArray().Select(r => (string)r!));
        Assert.Equal(1, (int)json["properties"]!["participants"]!["minItems"]!);
        Assert.Equal(["region"], json["properties"]!["extra"]!["required"]!.AsArray().Select(r => (string)r!));
    }

    [Fact]
    public void Items_carry_the_published_schema_of_each_asset_type()
    {
        var schema = Build(new ApplicationForm());
        var definition = schema["jsonSchema"]!["$defs"]!["asset_special"]!;
        var characteristics = definition["properties"]!["characteristics"]!;

        Assert.Equal(Machinery.SchemaVersionId, (long)definition["properties"]!["schemaVersionId"]!["const"]!);
        Assert.Equal(["color", "age"], characteristics["required"]!.AsArray().Select(r => (string)r!));
        Assert.Equal("integer", (string)characteristics["properties"]!["age"]!["type"]!);
        Assert.Equal(60m, (decimal)characteristics["properties"]!["age"]!["maximum"]!);
        Assert.Equal("#/$defs/asset_special", (string)schema["jsonSchema"]!["properties"]!["items"]!["items"]!["oneOf"]![0]!["$ref"]!);

        var ui = schema["ui"]!["assetTypes"]![0]!["fields"]!.AsArray();
        Assert.Equal(["select", "integer", "checkbox"], ui.Select(f => (string)f!["widget"]!));
        Assert.Equal("colors", (string)ui[0]!["dictionaryCode"]!);
        Assert.Equal("Внешний вид", (string)ui[0]!["group"]!);
    }

    [Fact]
    public void Terms_are_limited_by_the_product()
    {
        var terms = Build(new ApplicationForm())["jsonSchema"]!["properties"]!["terms"]!["properties"]!;

        Assert.Equal(["EUR"], terms["currency"]!["enum"]!.AsArray().Select(c => (string)c!));
        Assert.Equal(["Seasonal"], terms["scheduleType"]!["enum"]!.AsArray().Select(c => (string)c!));
        Assert.Equal(12m, (decimal)terms["termMonths"]!["minimum"]!);
        Assert.Equal(50m, (decimal)terms["advancePercent"]!["maximum"]!);
    }

    [Theory]
    [InlineData(CharacteristicKind.String, "string")]
    [InlineData(CharacteristicKind.Decimal, "number")]
    [InlineData(CharacteristicKind.Boolean, "boolean")]
    [InlineData(CharacteristicKind.Date, "string")]
    [InlineData(CharacteristicKind.MultiDictionary, "array")]
    [InlineData(CharacteristicKind.Money, "object")]
    public void Characteristic_types_map_to_json_schema(CharacteristicKind kind, string type) =>
        Assert.Equal(type, (string)FormSchemaBuilder.PropertySchema(Characteristic(1, "x", kind))["type"]!);

    [Fact]
    public void Scale_and_mask_become_multipleOf_and_pattern()
    {
        var money = FormSchemaBuilder.PropertySchema(Characteristic(1, "price", CharacteristicKind.Money, min: 0, scale: 2));
        var vin = FormSchemaBuilder.PropertySchema(Characteristic(2, "vin", CharacteristicKind.String) with { Pattern = "[A-HJ-NPR-Z0-9]{17}" });

        Assert.Equal(0.01m, (decimal)money["properties"]!["amount"]!["multipleOf"]!);
        Assert.Equal("^(?:[A-HJ-NPR-Z0-9]{17})$", (string)vin["pattern"]!);
    }

    [Fact]
    public void Catalog_kind_mirrors_characteristic_type() =>
        Assert.Equal(
            Enum.GetValues<LeaseCore.Catalog.Domain.CharacteristicType>().Select(t => (t.ToString(), (int)t)),
            Enum.GetValues<CharacteristicKind>().Select(t => (t.ToString(), (int)t)));
}
