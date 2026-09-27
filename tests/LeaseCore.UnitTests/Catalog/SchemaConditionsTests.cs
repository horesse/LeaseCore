using System.Text.Json.Nodes;
using CsCheck;
using LeaseCore.Catalog.Domain;
using LeaseCore.Catalog.Validation;
using static LeaseCore.UnitTests.Catalog.CatalogFixtures;

namespace LeaseCore.UnitTests.Catalog;

/// <summary>CHR-6 conditional visibility, requiredness and dependent dictionaries; CHR-8 computed characteristics.</summary>
public sealed class SchemaConditionsTests
{
    private static readonly DateOnly Date = new(2026, 9, 26);

    private static readonly CharacteristicDefinition Year = Definition("year", CharacteristicType.Integer);
    private static readonly CharacteristicDefinition Age = Definition("age", CharacteristicType.Integer);
    private static readonly CharacteristicDefinition Used = Definition("used", CharacteristicType.Boolean);
    private static readonly CharacteristicDefinition Hours = Definition("hours", CharacteristicType.Integer);
    private static readonly CharacteristicDefinition Warranty = Definition("warranty", CharacteristicType.String);

    private static List<(SchemaItem, CharacteristicDefinition)> Schema() =>
    [
        (new SchemaItem(Year.Id, "year", 1, true, null), Year),
        (new SchemaItem(Age.Id, "age", 2, false, null, Formula: "year([app.date]) - [item.chr.year]"), Age),
        (new SchemaItem(Used.Id, "used", 3, false, null), Used),
        (new SchemaItem(Hours.Id, "hours", 4, false, null, RequiredWhen: "coalesce([item.chr.used], false)"), Hours),
        (new SchemaItem(Warranty.Id, "warranty", 5, false, null, VisibleWhen: "coalesce([item.chr.age], 99) < 3"), Warranty),
    ];

    private static JsonObject Values(string json) => JsonNode.Parse(json)!.AsObject();

    [Fact]
    public void Age_is_computed_from_the_document_date_and_typed_values_are_replaced()
    {
        var resolution = SchemaConditions.Resolve(Schema(), Values("""{"year":2019,"age":1}"""), Date);

        Assert.Equal(7, resolution.Values["age"]!.GetValue<long>());
        Assert.Contains("age", resolution.Computed);
    }

    [Fact]
    public void Hours_are_required_only_for_used_machinery()
    {
        Assert.Contains("hours", SchemaConditions.Resolve(Schema(), Values("""{"year":2019,"used":true}"""), Date).Required);
        Assert.DoesNotContain("hours", SchemaConditions.Resolve(Schema(), Values("""{"year":2019,"used":false}"""), Date).Required);
        Assert.DoesNotContain("hours", SchemaConditions.Resolve(Schema(), Values("""{"year":2019}"""), Date).Required);
    }

    [Fact]
    public void Hidden_field_is_not_kept()
    {
        var old = SchemaConditions.Resolve(Schema(), Values("""{"year":2019,"warranty":"до 2027"}"""), Date);
        var fresh = SchemaConditions.Resolve(Schema(), Values("""{"year":2025,"warranty":"до 2027"}"""), Date);

        Assert.Contains("warranty", old.Hidden);
        Assert.False(old.Values.ContainsKey("warranty"));
        Assert.Equal("до 2027", fresh.Values["warranty"]!.GetValue<string>());
    }

    [Fact]
    public void Any_year_gives_the_age_and_resolving_again_changes_nothing()
    {
        Gen.Int[1950, 2026].Sample(year =>
        {
            var first = SchemaConditions.Resolve(Schema(), Values($$"""{"year":{{year}}}"""), Date);
            var again = SchemaConditions.Resolve(Schema(), first.Values, Date);
            return first.Values["age"]!.GetValue<long>() == 2026 - year && JsonNode.DeepEquals(first.Values, again.Values);
        });
    }

    [Fact]
    public void Check_reports_bad_formulas_self_reference_and_unknown_master()
    {
        var model = Definition("model", CharacteristicType.Dictionary, dictionary: "models");
        var problems = SchemaConditions.Check(
        [
            (new SchemaItem(Year.Id, "year", 1, false, null, Formula: "[item.chr.year] + 1"), Year),
            (new SchemaItem(Used.Id, "used", 2, false, null, VisibleWhen: "[item.chr.nope] > 1"), Used),
            (new SchemaItem(Hours.Id, "hours", 3, false, null, RequiredWhen: "[item.chr.year]"), Hours),
            (new SchemaItem(model.Id, "model", 4, false, null, DependsOn: "brand"), model),
        ]);

        Assert.Equal(["items.year.formula", "items.used.visibleWhen", "items.hours.requiredWhen", "items.model.dependsOn"], problems.Keys);
        Assert.Empty(SchemaConditions.Check(Schema().Select(i => (i.Item1, i.Item2)).ToList()));
    }

    [Fact]
    public void Dependent_value_must_be_a_child_of_the_chosen_master()
    {
        var brand = Definition("brand", CharacteristicType.Dictionary, dictionary: "brands");
        var model = Definition("model", CharacteristicType.Dictionary, dictionary: "models");
        SchemaField[] fields =
        [
            new(new SchemaItem(brand.Id, "brand", 1, false, null), brand),
            new(new SchemaItem(model.Id, "model", 2, false, null, DependsOn: "brand"), model),
        ];
        var active = new Dictionary<string, IReadOnlySet<string>>
        {
            ["brands"] = new HashSet<string> { "mtz", "deere" },
            ["models"] = new HashSet<string> { "mtz", "deere", "mtz-82", "deere-6m" },
        };
        var parents = new Dictionary<string, IReadOnlyDictionary<string, string?>>
        {
            ["models"] = new Dictionary<string, string?> { ["mtz"] = null, ["deere"] = null, ["mtz-82"] = "mtz", ["deere-6m"] = "deere" },
        };

        Assert.Empty(AssetValueValidator.Validate(fields, Values("""{"brand":"mtz","model":"mtz-82"}"""), active, parents));
        Assert.Contains("не относится", AssetValueValidator.Validate(fields, Values("""{"brand":"mtz","model":"deere-6m"}"""), active, parents)[0].Message, StringComparison.Ordinal);
        Assert.Contains("сначала выберите", AssetValueValidator.Validate(fields, Values("""{"model":"mtz-82"}"""), active, parents)[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Only_strings_and_integers_can_be_unique()
    {
        Assert.Throws<LeaseCore.SharedKernel.Errors.DomainException>(() => Definition("price", CharacteristicType.Decimal, new CharacteristicRules { Unique = true }));
        Assert.True(Definition("vin", CharacteristicType.String, new CharacteristicRules { Unique = true }).Rules.Unique);
    }
}
