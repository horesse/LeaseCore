using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Formulas;
using LeaseCore.Products.Contracts;
using LeaseCore.Products.Domain;

namespace LeaseCore.Products.Formulas;

/// <summary>Where a formula variable comes from (вне ТЗ): the groups of the variable panel.</summary>
public enum VariableGroup
{
    /// <summary>The application's terms and additional fields: <c>app.*</c>.</summary>
    Application = 1,

    /// <summary>One item of the application: <c>item.*</c>, including its characteristics.</summary>
    Item,

    /// <summary>The client: <c>client.*</c>.</summary>
    Client,

    /// <summary>Values of the product version itself: <c>product.*</c>.</summary>
    Product,
}

/// <param name="Description">What the formula check reports, as in <see cref="FormulaVariable"/>.</param>
/// <param name="Label">Short name shown in place of the code.</param>
/// <param name="Source">Where the value comes from, in the words of the screens.</param>
/// <param name="DictionaryCode">For a dictionary characteristic, the dictionary its codes come from.</param>
public sealed record VariableInfo(
    string Name, FormulaType Type, string Description, string Label, VariableGroup Group, string Source, string? DictionaryCode);

/// <summary>
/// FRM-2: the variable catalog of a product version, built from the application form and the characteristics:
/// <c>[app.*]</c> (terms and additional fields <c>[app.chr.&lt;code&gt;]</c>), <c>[item.*]</c> with
/// <c>[item.chr.&lt;code&gt;]</c> from the published schemas of the allowed asset types, <c>[client.type]</c> and
/// <c>[product.*]</c>. Also turns application terms into variable values for evaluation.
/// </summary>
public static class ProductVariables
{
    /// <summary>FRM-2 descriptions that differ from the label: the formula check quotes them.</summary>
    private static readonly Dictionary<string, string> Descriptions = new(StringComparer.Ordinal)
    {
        ["app.scheduleType"] = "Тип графика: Annuity, Differentiated, Seasonal",
        ["client.type"] = "Тип клиента: Individual, Entrepreneur, Organization",
        ["item.assetType"] = "Код вида имущества",
        ["product.baseRate"] = "Ставка продукта, % годовых",
        ["product.baseAdvance"] = "Аванс продукта, %",
        ["product.baseCommission"] = "Комиссия продукта, %",
    };

    public static VariableCatalog Build(
        IReadOnlyList<AssetSchemaInfo> schemas, IReadOnlyList<CharacteristicInfo> extraFields, IReadOnlyList<LookupTable>? tables = null) =>
        new(Describe(schemas, extraFields).Select(v => new FormulaVariable(v.Name, v.Type, v.Description)), tables);

    /// <summary>
    /// The variables of <see cref="Build"/> with what a product owner needs to read a formula (вне ТЗ): a short
    /// label, the group and where the value comes from. A characteristic shared by several asset types is listed once
    /// and names all of them.
    /// </summary>
    public static IReadOnlyList<VariableInfo> Describe(IReadOnlyList<AssetSchemaInfo> schemas, IReadOnlyList<CharacteristicInfo> extraFields)
    {
        List<VariableInfo> variables =
        [
            Fixed("app.date", FormulaType.Date, "Дата заявления", VariableGroup.Application, "Заявление: дата создания"),
            Fixed("app.term", FormulaType.Decimal, "Срок, мес.", VariableGroup.Application, "Заявление › Условия › «Срок»"),
            Fixed("app.advance", FormulaType.Decimal, "Аванс, %", VariableGroup.Application, "Заявление › Условия › «Аванс»"),
            Fixed("app.cost", FormulaType.Decimal, "Стоимость предметов лизинга", VariableGroup.Application,
                "Заявление: сумма стоимостей всех предметов"),
            Fixed("app.itemCount", FormulaType.Decimal, "Количество предметов", VariableGroup.Application,
                "Заявление: число предметов лизинга в заявлении"),
            Fixed("app.amount", FormulaType.Decimal, "Сумма финансирования", VariableGroup.Application,
                "Заявление: стоимость предметов за вычетом аванса"),
            Fixed("app.currency", FormulaType.String, "Валюта", VariableGroup.Application, "Заявление › Условия › «Валюта», код: BYN, EUR, USD"),
            Fixed("app.scheduleType", FormulaType.String, "Тип графика", VariableGroup.Application,
                "Заявление › Условия › «Тип графика», код: Annuity, Differentiated, Seasonal"),
            Fixed("item.assetType", FormulaType.String, "Вид имущества", VariableGroup.Item, "Заявление › Предметы › «Вид», код вида"),
            Fixed("item.cost", FormulaType.Decimal, "Стоимость предмета", VariableGroup.Item, "Заявление › Предметы › «Стоимость»"),
            Fixed("client.type", FormulaType.String, "Тип клиента", VariableGroup.Client,
                "Карточка клиента, код: Individual, Entrepreneur, Organization"),
            Fixed("product.code", FormulaType.String, "Код продукта", VariableGroup.Product, "Этот продукт: код"),
            Fixed("product.baseRate", FormulaType.Decimal, "База ставки", VariableGroup.Product, "Этот продукт › Цена › Ставка: значение над формулой"),
            Fixed("product.baseAdvance", FormulaType.Decimal, "База аванса", VariableGroup.Product,
                "Этот продукт › Цена › Минимальный аванс: значение над формулой"),
            Fixed("product.baseCommission", FormulaType.Decimal, "База комиссии", VariableGroup.Product,
                "Этот продукт › Цена › Комиссия: значение над формулой"),
            Fixed("product.penaltyRate", FormulaType.Decimal, "Пеня, % в день", VariableGroup.Product, "Этот продукт › Договор и платежи › «Пеня»"),
        ];

        var fields = schemas
            .SelectMany(s => s.Fields.Select(f => (Schema: s, Field: f)))
            .Where(x => TypeOf(x.Field.Characteristic.Type) is not null)
            .GroupBy(x => x.Field.Characteristic.Code, StringComparer.Ordinal);
        foreach (var group in fields)
        {
            var characteristic = group.First().Field.Characteristic;
            var types = string.Join(", ", group.Select(x => $"«{x.Schema.Name}»" + (x.Field.Inherited ? " (от родительского вида)" : string.Empty)));
            variables.Add(new VariableInfo(
                $"item.chr.{characteristic.Code}",
                TypeOf(characteristic.Type)!.Value,
                Label(characteristic),
                Label(characteristic),
                VariableGroup.Item,
                $"Заявление › Предметы › «{characteristic.Name}». Характеристика вида {types}" + Dictionary(characteristic),
                characteristic.DictionaryCode));
        }

        foreach (var characteristic in extraFields)
        {
            if (TypeOf(characteristic.Type) is { } type)
            {
                variables.Add(new VariableInfo(
                    $"app.chr.{characteristic.Code}",
                    type,
                    Label(characteristic),
                    Label(characteristic),
                    VariableGroup.Application,
                    $"Заявление › Дополнительные поля › «{characteristic.Name}»" + Dictionary(characteristic),
                    characteristic.DictionaryCode));
            }
        }

        return variables;
    }

    /// <summary>Values of the <c>app.*</c>, <c>client.*</c> and <c>product.*</c> variables.</summary>
    public static Dictionary<string, object?> Application(
        string productCode, ProductTerms product, ApplicationTerms terms, IReadOnlyDictionary<string, CharacteristicKind> extraTypes)
    {
        var cost = terms.Items.Sum(i => i.Cost);
        var values = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["app.date"] = terms.Date,
            ["app.term"] = (decimal)terms.TermMonths,
            ["app.advance"] = terms.AdvancePercent,
            ["app.cost"] = cost,
            ["app.itemCount"] = (decimal)terms.Items.Count,
            ["app.amount"] = FinancedAmount(cost, terms.AdvancePercent),
            ["app.currency"] = terms.Currency,
            ["app.scheduleType"] = terms.ScheduleType.ToString(),
            ["client.type"] = terms.ClientType.ToString(),
            ["product.code"] = productCode,
            ["product.baseRate"] = product.Rate.Value,
            ["product.baseAdvance"] = product.Advance.Value,
            ["product.baseCommission"] = product.Commission.Value,
            ["product.penaltyRate"] = product.PenaltyRatePerDay,
        };

        AddCharacteristics(values, "app.chr.", terms.Extra, extraTypes);
        return values;
    }

    /// <summary>Application values plus the <c>item.*</c> variables of one item.</summary>
    public static Dictionary<string, object?> Item(
        Dictionary<string, object?> application, ApplicationItem item, AssetSchemaInfo? schema)
    {
        var values = new Dictionary<string, object?>(application, StringComparer.Ordinal)
        {
            ["item.assetType"] = schema?.Code,
            ["item.cost"] = item.Cost,
        };

        var types = schema?.Fields.ToDictionary(f => f.Characteristic.Code, f => f.Characteristic.Type, StringComparer.Ordinal)
            ?? new Dictionary<string, CharacteristicKind>(StringComparer.Ordinal);
        AddCharacteristics(values, "item.chr.", item.Characteristics, types);
        return values;
    }

    /// <summary>Cost less the advance. Not rounded: it only feeds checks and formulas, never a payment line.</summary>
    public static decimal FinancedAmount(decimal cost, decimal advancePercent) => cost - (cost * advancePercent / 100m);

    /// <summary>Formula type of a characteristic; <c>null</c> for a multi-value dictionary, which formulas cannot use.</summary>
    public static FormulaType? TypeOf(CharacteristicKind kind) => kind switch
    {
        CharacteristicKind.String or CharacteristicKind.Dictionary => FormulaType.String,
        CharacteristicKind.Integer or CharacteristicKind.Decimal or CharacteristicKind.Money => FormulaType.Decimal,
        CharacteristicKind.Boolean => FormulaType.Boolean,
        CharacteristicKind.Date => FormulaType.Date,
        _ => null,
    };

    private static void AddCharacteristics(
        Dictionary<string, object?> values, string prefix, JsonObject? source, IReadOnlyDictionary<string, CharacteristicKind> types)
    {
        foreach (var (code, kind) in types)
        {
            if (TypeOf(kind) is not null)
            {
                values[prefix + code] = source is not null && source.TryGetPropertyValue(code, out var node) ? Convert(kind, node) : null;
            }
        }
    }

    /// <summary>JSON value of a characteristic (shapes as in CHR-4) to a formula value; <c>null</c> if it does not fit.</summary>
    private static object? Convert(CharacteristicKind kind, JsonNode? node)
    {
        if (node is null)
        {
            return null;
        }

        if (kind == CharacteristicKind.Money)
        {
            node = node is JsonObject money && money.TryGetPropertyValue("amount", out var amount) ? amount : null;
            kind = CharacteristicKind.Decimal;
        }

        if (node is not JsonValue value)
        {
            return null;
        }

        return kind switch
        {
            CharacteristicKind.Integer or CharacteristicKind.Decimal when value.GetValueKind() == JsonValueKind.Number
                => decimal.Parse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture),
            CharacteristicKind.Boolean when value.TryGetValue<bool>(out var flag) => flag,
            CharacteristicKind.Date when value.TryGetValue<string>(out var text)
                && DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) => date,
            CharacteristicKind.String or CharacteristicKind.Dictionary when value.TryGetValue<string>(out var text) => text,
            _ => null,
        };
    }

    /// <summary>FRM-9: the inputs of an evaluation as invariant text.</summary>
    public static IReadOnlyList<FormulaTrace> Trace(IReadOnlyList<FormulaInput> inputs) =>
        inputs.Select(i => new FormulaTrace(i.Name, i.Value switch
        {
            null => null,
            decimal number => number.ToString("0.############################", CultureInfo.InvariantCulture),
            bool flag => flag ? "true" : "false",
            DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            var other => System.Convert.ToString(other, CultureInfo.InvariantCulture),
        })).ToList();

    private static VariableInfo Fixed(string name, FormulaType type, string label, VariableGroup group, string source) =>
        new(name, type, Descriptions.GetValueOrDefault(name, label), label, group, source, null);


    private static string Dictionary(CharacteristicInfo characteristic) =>
        characteristic.DictionaryCode is { } code ? $", справочник «{code}»" : string.Empty;

    private static string Label(CharacteristicInfo characteristic) =>
        characteristic.Unit is { } unit ? $"{characteristic.Name}, {unit}" : characteristic.Name;
}
