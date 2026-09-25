using System.Text.Json.Nodes;
using LeaseCore.Catalog.Domain;
using LeaseCore.Catalog.Validation;
using static LeaseCore.UnitTests.Catalog.CatalogFixtures;

namespace LeaseCore.UnitTests.Catalog;

/// <summary>CHR-4: values are checked against the definition on the backend.</summary>
public sealed class AssetValueValidatorTests
{
    private static readonly Dictionary<string, IReadOnlySet<string>> Dictionaries = new()
    {
        ["colors"] = new HashSet<string> { "red", "green" },
        ["options"] = new HashSet<string> { "gps", "winch", "cab" },
        ["currencies"] = new HashSet<string> { "BYN", "EUR", "USD" },
    };

    private static IReadOnlyList<string> Errors(SchemaField field, string json) =>
        AssetValueValidator.Validate([field], JsonNode.Parse(json)!.AsObject(), Dictionaries).Select(e => e.Code).ToList();

    [Fact]
    public void E1_values_pass_and_wrong_types_fail()
    {
        var color = Field(Definition("color", CharacteristicType.Dictionary, dictionary: "colors"), required: true);
        var age = Field(Definition("age", CharacteristicType.Integer, new CharacteristicRules { Min = 0, Max = 100 }));
        var owned = Field(Definition("owned", CharacteristicType.Boolean));

        var ok = AssetValueValidator.Validate([color, age, owned], JsonNode.Parse("""{"color":"red","age":7,"owned":true}""")!.AsObject(), Dictionaries);
        var bad = AssetValueValidator.Validate([color, age, owned], JsonNode.Parse("""{"color":"blue","age":7.5,"owned":"yes"}""")!.AsObject(), Dictionaries);

        Assert.Empty(ok);
        Assert.Equal(["color", "age", "owned"], bad.Select(e => e.Code));
    }

    [Fact]
    public void Required_value_must_be_present_and_optional_may_be_null()
    {
        var vin = Field(Definition("vin", CharacteristicType.String), required: true);
        var note = Field(Definition("note", CharacteristicType.String));

        var errors = AssetValueValidator.Validate([vin, note], JsonNode.Parse("""{"note":null}""")!.AsObject(), Dictionaries);

        Assert.Equal("vin", Assert.Single(errors).Code);
        Assert.Contains("обязательное", errors[0].Message);
    }

    [Fact]
    public void Unknown_code_is_rejected()
    {
        var vin = Field(Definition("vin", CharacteristicType.String));

        Assert.Equal(["mileage"], Errors(vin, """{"mileage":1000}"""));
    }

    [Theory]
    [InlineData("\"WDB1234561A234567\"", true)]
    [InlineData("\"WDB12345\"", false)]
    [InlineData("\"wdb1234561a234567\"", false)]
    [InlineData("17", false)]
    public void String_checks_length_and_mask(string value, bool valid)
    {
        var vin = Field(Definition("vin", CharacteristicType.String, new CharacteristicRules { MinLength = 17, MaxLength = 17, Pattern = "[A-HJ-NPR-Z0-9]+" }));

        Assert.Equal(valid, Errors(vin, $$"""{"vin":{{value}}}""").Count == 0);
    }

    [Theory]
    [InlineData("12.5", true)]
    [InlineData("12.505", false)]
    [InlineData("-1", false)]
    [InlineData("\"12\"", false)]
    public void Decimal_checks_range_and_scale(string value, bool valid)
    {
        var power = Field(Definition("power", CharacteristicType.Decimal, new CharacteristicRules { Min = 0, Scale = 2 }));

        Assert.Equal(valid, Errors(power, $$"""{"power":{{value}}}""").Count == 0);
    }

    [Theory]
    [InlineData("\"2024-02-29\"", true)]
    [InlineData("\"2023-02-29\"", false)]
    [InlineData("\"29.02.2024\"", false)]
    public void Date_is_iso(string value, bool valid)
    {
        var date = Field(Definition("made_on", CharacteristicType.Date));

        Assert.Equal(valid, Errors(date, $$"""{"made_on":{{value}}}""").Count == 0);
    }

    [Theory]
    [InlineData("""["gps","winch"]""", true)]
    [InlineData("""["gps","gps"]""", false)]
    [InlineData("""["gps","laser"]""", false)]
    [InlineData("\"gps\"", false)]
    public void Multi_dictionary_takes_distinct_active_codes(string value, bool valid)
    {
        var options = Field(Definition("options", CharacteristicType.MultiDictionary, dictionary: "options"));

        Assert.Equal(valid, Errors(options, $$"""{"options":{{value}}}""").Count == 0);
    }

    [Theory]
    [InlineData("""{"amount":1000.50,"currency":"EUR"}""", true)]
    [InlineData("""{"amount":1000.505,"currency":"EUR"}""", false)]
    [InlineData("""{"amount":1000,"currency":"XYZ"}""", false)]
    [InlineData("""{"amount":1000}""", false)]
    [InlineData("1000", false)]
    public void Money_is_amount_and_currency_from_the_dictionary(string value, bool valid)
    {
        var price = Field(Definition("price", CharacteristicType.Money, new CharacteristicRules { Min = 0, Scale = 2 }));

        Assert.Equal(valid, Errors(price, $$"""{"price":{{value}}}""").Count == 0);
    }

    [Fact]
    public void Missing_dictionary_is_reported()
    {
        var color = Field(Definition("color", CharacteristicType.Dictionary, dictionary: "paints"));

        Assert.Contains("не найден", AssetValueValidator.Validate([color], JsonNode.Parse("""{"color":"red"}""")!.AsObject(), Dictionaries).Single().Message);
    }
}
