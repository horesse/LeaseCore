using LeaseCore.Catalog.Contracts;
using LeaseCore.Products.Domain;
using LeaseCore.Products.Formulas;

namespace LeaseCore.UnitTests.Products;

internal static class ProductFixtures
{
    private static long _nextId = 1000;

    public const long SpecialMachinery = 10;

    public static readonly CharacteristicInfo Age = Characteristic(1, "age", CharacteristicKind.Integer, min: 0, max: 60);

    public static readonly CharacteristicInfo Used = Characteristic(2, "used", CharacteristicKind.Boolean);

    public static readonly CharacteristicInfo Color = Characteristic(3, "color", CharacteristicKind.Dictionary, dictionary: "colors");

    public static readonly CharacteristicInfo Region = Characteristic(4, "region", CharacteristicKind.String);

    /// <summary>«Спецтехника» with «Возраст», «Б/у» and «Цвет», published.</summary>
    public static readonly AssetSchemaInfo Machinery = new(SpecialMachinery, "special", "Спецтехника", 55, 1,
    [
        new SchemaFieldInfo(Color, 1, true, "Внешний вид", false),
        new SchemaFieldInfo(Age, 2, true, null, false),
        new SchemaFieldInfo(Used, 3, false, null, false),
    ]);

    public static readonly ProductReferences References = new([Machinery], [Region], new HashSet<string> { "BYN", "EUR", "USD" });

    public static CharacteristicInfo Characteristic(
        long id, string code, CharacteristicKind type, string? dictionary = null, decimal? min = null, decimal? max = null, int? scale = null) =>
        new(id, code, code, type, dictionary, null, null, false, false, null, null, null, min, max, scale);

    public static Product Product(string code = "agro")
    {
        var product = LeaseCore.Products.Domain.Product.Create(code, "Спецтехника для агро");
        SetId(product, Interlocked.Increment(ref _nextId));
        return product;
    }

    public static ProductVersion Draft(Product product, int number = 1, ProductVersion? source = null)
    {
        var version = ProductVersion.Draft(product, number, source);
        SetId(version, Interlocked.Increment(ref _nextId));
        return version;
    }

    /// <summary>E2: «Спецтехника для агро, EUR, сезонный график» with «Возраст &gt; 5 лет → аванс ≥ 30%».</summary>
    public static ProductTerms AgroTerms(decimal rate = 12) => new()
    {
        AssetTypeIds = [SpecialMachinery],
        Currencies = ["EUR"],
        ScheduleTypes = [LeaseCore.Products.Contracts.ScheduleType.Seasonal],
        TermMonths = new NumberRange(12, 60),
        AdvancePercent = new NumberRange(10, 50),
        Amounts = [new AmountLimit("EUR", 10_000, 2_000_000)],
        Rate = Pricing.Fixed(rate),
    };

    public static readonly EligibilityRule OldMachineryAdvance =
        new("old_advance", "Старая техника", "[item.chr.age] > 5", "[app.advance] >= 30", "Для техники старше 5 лет аванс не меньше 30%.");

    private static void SetId(object entity, long id) => entity.GetType().GetProperty("Id")!.SetValue(entity, id);
}
