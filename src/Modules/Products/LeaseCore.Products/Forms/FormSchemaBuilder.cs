using System.Text.Json.Nodes;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Products.Contracts;
using LeaseCore.Products.Domain;

namespace LeaseCore.Products.Forms;

/// <summary>
/// PRD-5: one description of the application form of a product version: a JSON Schema (draft 2020-12) of the
/// application document plus UI metadata (sections in order, titles, widgets, hints, groups), so the frontend
/// renders the form without hard-coded fields. Asset characteristics come from the latest published schema of
/// each allowed asset type, so a new characteristic shows up without a new product version. Eligibility rules
/// are not expressible in JSON Schema: the backend checks them (PRD-3).
/// </summary>
public static class FormSchemaBuilder
{
    private static readonly Dictionary<FormSection, string> Titles = new()
    {
        [FormSection.Client] = "Клиент",
        [FormSection.Items] = "Предметы лизинга",
        [FormSection.Terms] = "Условия",
        [FormSection.Participants] = "Участники",
        [FormSection.Files] = "Файлы",
        [FormSection.Extra] = "Дополнительно",
    };

    public static JsonObject Build(
        Product product, ProductVersion version, IReadOnlyList<AssetSchemaInfo> schemas, IReadOnlyList<CharacteristicInfo> extraFields)
    {
        var terms = version.Terms;
        var options = version.Form.Options;
        var sections = version.Form.Sections.Where(s => s.Enabled).OrderBy(s => s.Order).ToList();
        var published = schemas.Where(s => s.SchemaVersionId is not null && terms.AssetTypeIds.Contains(s.AssetTypeId)).ToList();

        var properties = new JsonObject();
        var required = new JsonArray();
        var defs = new JsonObject();
        var ui = new JsonArray();

        foreach (var section in sections)
        {
            var key = Key(section.Section);
            properties[key] = section.Section switch
            {
                FormSection.Client => ClientSchema(terms),
                FormSection.Items => ItemsSchema(published, section.Required, defs, options),
                FormSection.Terms => TermsSchema(terms, options),
                FormSection.Participants => ListSchema(ParticipantSchema(), section.Required),
                FormSection.Files => ListSchema(FileSchema(), section.Required),
                _ => CharacteristicsSchema(ExtraFields(version.Form, extraFields)),
            };

            if (section.Required || section.Section == FormSection.Extra && version.Form.ExtraFields.Any(f => f.Required))
            {
                required.Add(key);
            }

            ui.Add(new JsonObject
            {
                ["key"] = key,
                ["title"] = Titles[section.Section],
                ["order"] = section.Order,
                ["required"] = section.Required,
                ["fields"] = section.Section switch
                {
                    FormSection.Client => Fields(new JsonObject { ["key"] = "partyId", ["title"] = "Клиент", ["widget"] = "party", ["clientTypes"] = Array(terms.ClientTypes.Select(t => t.ToString())) }),
                    FormSection.Terms => TermsUi(terms, options),
                    FormSection.Participants => Fields(
                        new JsonObject { ["key"] = "role", ["title"] = "Роль", ["widget"] = "select" },
                        new JsonObject { ["key"] = "partyId", ["title"] = "Лицо", ["widget"] = "party" }),
                    FormSection.Files => Fields(new JsonObject { ["key"] = "fileId", ["title"] = "Файл", ["widget"] = "file" }),
                    FormSection.Extra => CharacteristicsUi(ExtraFields(version.Form, extraFields)),
                    _ => Fields(
                        new JsonObject { ["key"] = "assetTypeId", ["title"] = "Вид имущества", ["widget"] = "assetType" },
                        new JsonObject { ["key"] = "purchaseCurrency", ["title"] = "Валюта покупки", ["widget"] = "dictionary", ["dictionaryCode"] = "currencies" },
                        new JsonObject { ["key"] = "cost", ["title"] = "Стоимость", ["widget"] = "money" },
                        new JsonObject { ["key"] = "supplierId", ["title"] = "Поставщик", ["widget"] = "party", ["role"] = "Partner" }),
                },
            });
        }

        return new JsonObject
        {
            ["productId"] = product.Id,
            ["productVersionId"] = version.Id,
            ["product"] = new JsonObject { ["code"] = product.Code, ["name"] = product.Name, ["version"] = version.Number },
            ["jsonSchema"] = new JsonObject
            {
                ["$schema"] = "https://json-schema.org/draft/2020-12/schema",
                ["title"] = $"Заявление: {product.Name}, версия {version.Number}",
                ["type"] = "object",
                ["properties"] = properties,
                ["required"] = required,
                ["$defs"] = defs,
            },
            ["ui"] = new JsonObject
            {
                ["sections"] = ui,
                ["leaseback"] = options.Leaseback,
                ["collateral"] = options.Collateral,
                ["assetTypes"] = new JsonArray(published.Select(s => (JsonNode)new JsonObject
                {
                    ["id"] = s.AssetTypeId,
                    ["code"] = s.Code,
                    ["name"] = s.Name,
                    ["schemaVersionId"] = s.SchemaVersionId,
                    ["definition"] = $"#/$defs/{AssetDef(s)}",
                    ["identifierCharacteristic"] = s.Operations?.IdentifierCharacteristic,
                    ["fields"] = CharacteristicsUi(s.Fields),
                }).ToArray()),
            },
        };
    }

    /// <summary>CHR-1 characteristic as a JSON Schema property, in the shapes CHR-4 validates.</summary>
    public static JsonObject PropertySchema(CharacteristicInfo c)
    {
        var schema = new JsonObject { ["title"] = c.Name };
        if (c.Hint is { } hint)
        {
            schema["description"] = hint;
        }

        switch (c.Type)
        {
            case CharacteristicKind.String:
                schema["type"] = "string";
                Set(schema, "minLength", c.MinLength);
                Set(schema, "maxLength", c.MaxLength);
                if (c.Pattern is { } pattern)
                {
                    schema["pattern"] = $"^(?:{pattern})$";
                }

                break;
            case CharacteristicKind.Integer:
                schema["type"] = "integer";
                Set(schema, "minimum", c.Min);
                Set(schema, "maximum", c.Max);
                break;
            case CharacteristicKind.Decimal:
                schema["type"] = "number";
                Set(schema, "minimum", c.Min);
                Set(schema, "maximum", c.Max);
                Set(schema, "multipleOf", Step(c.Scale));
                break;
            case CharacteristicKind.Boolean:
                schema["type"] = "boolean";
                break;
            case CharacteristicKind.Date:
                schema["type"] = "string";
                schema["format"] = "date";
                break;
            case CharacteristicKind.Dictionary:
                schema["type"] = "string";
                break;
            case CharacteristicKind.MultiDictionary:
                schema["type"] = "array";
                schema["items"] = new JsonObject { ["type"] = "string" };
                schema["uniqueItems"] = true;
                break;
            case CharacteristicKind.Money:
                var amount = new JsonObject { ["type"] = "number" };
                Set(amount, "minimum", c.Min);
                Set(amount, "maximum", c.Max);
                Set(amount, "multipleOf", Step(c.Scale));
                schema["type"] = "object";
                schema["properties"] = new JsonObject { ["amount"] = amount, ["currency"] = new JsonObject { ["type"] = "string" } };
                schema["required"] = new JsonArray("amount", "currency");
                schema["additionalProperties"] = false;
                break;
        }

        return schema;
    }

    private static JsonObject ClientSchema(ProductTerms terms) => new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject { ["partyId"] = new JsonObject { ["type"] = "integer" } },
        ["required"] = new JsonArray("partyId"),
        ["x-clientTypes"] = Array(terms.ClientTypes.Select(t => t.ToString())),
    };

    private static JsonObject ItemsSchema(IReadOnlyList<AssetSchemaInfo> schemas, bool required, JsonObject defs, ApplicationFormOptions options)
    {
        foreach (var schema in schemas)
        {
            var definition = new JsonObject
            {
                ["title"] = schema.Name,
                ["type"] = "object",
                ["properties"] = new JsonObject
                {
                    ["assetTypeId"] = new JsonObject { ["const"] = schema.AssetTypeId },
                    ["schemaVersionId"] = new JsonObject { ["const"] = schema.SchemaVersionId },
                    ["cost"] = new JsonObject { ["type"] = "number", ["exclusiveMinimum"] = 0, ["multipleOf"] = 0.01m },
                    ["purchaseCurrency"] = new JsonObject { ["type"] = "string", ["pattern"] = "^[A-Z]{3}$" },
                    ["manufacturerSubsidy"] = new JsonObject { ["type"] = "number", ["minimum"] = 0, ["multipleOf"] = 0.01m },
                    ["subsidyBasis"] = new JsonObject { ["type"] = "string", ["maxLength"] = 300 },
                    ["supplierId"] = new JsonObject { ["type"] = "integer" },
                    ["characteristics"] = CharacteristicsSchema(schema.Fields),
                },
                ["required"] = new JsonArray("assetTypeId", "schemaVersionId", "cost", "characteristics"),
                ["additionalProperties"] = false,
            };
            if (!options.ManufacturerSubsidy && definition["properties"] is JsonObject properties)
            {
                properties.Remove("manufacturerSubsidy");
                properties.Remove("subsidyBasis");
            }
            defs[AssetDef(schema)] = definition;
        }

        var items = new JsonObject
        {
            ["type"] = "array",
            ["items"] = new JsonObject
            {
                ["oneOf"] = new JsonArray(schemas.Select(s => (JsonNode)new JsonObject { ["$ref"] = $"#/$defs/{AssetDef(s)}" }).ToArray()),
            },
        };
        if (required)
        {
            items["minItems"] = 1;
        }

        return items;
    }

    private static JsonObject TermsSchema(ProductTerms terms, ApplicationFormOptions options)
    {
        var amount = terms.Amounts.Count == 0
            ? null
            : new JsonArray(terms.Amounts.Select(a => (JsonNode)new JsonObject { ["currency"] = a.Currency, ["min"] = a.Min, ["max"] = a.Max }).ToArray());

        var schema = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = new JsonObject
            {
                ["currency"] = new JsonObject { ["enum"] = Array(terms.Currencies) },
                ["bynSettlement"] = new JsonObject { ["type"] = "boolean" },
                ["termMonths"] = new JsonObject { ["type"] = "integer", ["minimum"] = terms.TermMonths.Min, ["maximum"] = terms.TermMonths.Max },
                ["advancePercent"] = new JsonObject { ["type"] = "number", ["minimum"] = terms.AdvancePercent.Min, ["maximum"] = terms.AdvancePercent.Max },
                ["scheduleType"] = new JsonObject { ["enum"] = Array(terms.ScheduleTypes.Select(t => t.ToString())) },
                ["paymentDay"] = new JsonObject { ["type"] = "integer", ["minimum"] = 1, ["maximum"] = 28 },
                ["monthlyInsurancePremium"] = new JsonObject { ["type"] = "number", ["minimum"] = 0, ["maximum"] = 1_000_000_000m, ["multipleOf"] = 0.01m },
            },
            ["required"] = new JsonArray("currency", "termMonths", "advancePercent", "scheduleType", "paymentDay"),
            ["additionalProperties"] = false,
            ["x-amountLimits"] = amount,
        };
        var properties = (JsonObject)schema["properties"]!;
        if (!options.BynSettlement) properties.Remove("bynSettlement");
        if (!options.MonthlyInsurancePremium) properties.Remove("monthlyInsurancePremium");
        return schema;
    }

    private static JsonArray TermsUi(ProductTerms terms, ApplicationFormOptions options)
    {
        var fields = Fields(
        new JsonObject { ["key"] = "currency", ["title"] = "Валюта финансирования и графика", ["widget"] = "select" },
        new JsonObject { ["key"] = "termMonths", ["title"] = "Срок", ["widget"] = "integer", ["unit"] = "мес." },
        new JsonObject { ["key"] = "advancePercent", ["title"] = "Аванс", ["widget"] = "decimal", ["unit"] = "%", ["hint"] = MinAdvanceHint(terms) },
        new JsonObject { ["key"] = "scheduleType", ["title"] = "Тип графика", ["widget"] = "select" },
        new JsonObject { ["key"] = "paymentDay", ["title"] = "День платежа", ["widget"] = "integer" },
        new JsonObject { ["key"] = "bynSettlement", ["title"] = "Расчёты в BYN по курсу на дату оплаты", ["widget"] = "checkbox",
            ["hint"] = "График ведётся в валюте финансирования, оплата производится в BYN." },
        new JsonObject { ["key"] = "monthlyInsurancePremium", ["title"] = "Страховой взнос в месяц", ["widget"] = "money",
            ["hint"] = "В валюте графика. Взнос добавляется к каждому лизинговому платежу." });
        foreach (var field in fields.Where(f => (string?)f?["key"] switch
        {
            "monthlyInsurancePremium" => !options.MonthlyInsurancePremium,
            "bynSettlement" => !options.BynSettlement,
            _ => false,
        }).ToList())
            fields.Remove(field);
        return fields;
    }

    private static string? MinAdvanceHint(ProductTerms terms) => terms.Advance.Kind == PricingKind.Formula
        ? "Минимальный аванс зависит от предметов лизинга и считается по правилам продукта."
        : null;

    private static JsonObject ParticipantSchema() => new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["role"] = new JsonObject { ["enum"] = new JsonArray("Guarantor", "CoLessee", "Agent") },
            ["partyId"] = new JsonObject { ["type"] = "integer" },
        },
        ["required"] = new JsonArray("role", "partyId"),
        ["additionalProperties"] = false,
    };

    private static JsonObject FileSchema() => new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject { ["fileId"] = new JsonObject { ["type"] = "string" }, ["name"] = new JsonObject { ["type"] = "string" } },
        ["required"] = new JsonArray("fileId"),
    };

    private static JsonObject ListSchema(JsonObject item, bool required)
    {
        var list = new JsonObject { ["type"] = "array", ["items"] = item };
        if (required)
        {
            list["minItems"] = 1;
        }

        return list;
    }

    private static List<SchemaFieldInfo> ExtraFields(ApplicationForm form, IReadOnlyList<CharacteristicInfo> characteristics)
    {
        var byId = characteristics.ToDictionary(c => c.Id);
        return form.ExtraFields
            .Where(f => byId.ContainsKey(f.CharacteristicId))
            .OrderBy(f => f.Order)
            .Select(f => new SchemaFieldInfo(byId[f.CharacteristicId], f.Order, f.Required, f.Group, false))
            .ToList();
    }

    private static JsonObject CharacteristicsSchema(IReadOnlyList<SchemaFieldInfo> fields)
    {
        var properties = new JsonObject();
        foreach (var field in fields)
        {
            properties[field.Characteristic.Code] = PropertySchema(field.Characteristic);
        }

        return new JsonObject
        {
            ["type"] = "object",
            ["properties"] = properties,
            ["required"] = Array(fields.Where(f => f.Required).Select(f => f.Characteristic.Code)),
            ["additionalProperties"] = false,
        };
    }

    private static JsonArray CharacteristicsUi(IReadOnlyList<SchemaFieldInfo> fields) => new(fields
        .OrderBy(f => f.Order)
        .Select(f => (JsonNode)new JsonObject
        {
            ["key"] = f.Characteristic.Code,
            ["title"] = f.Characteristic.Name,
            ["widget"] = Widget(f.Characteristic.Type),
            ["dictionaryCode"] = f.Characteristic.DictionaryCode,
            ["unit"] = f.Characteristic.Unit,
            ["hint"] = f.Characteristic.Hint,
            ["group"] = f.Group,
            ["order"] = f.Order,
            ["required"] = f.Required,
            ["sensitive"] = f.Characteristic.IsSensitive,
            ["unique"] = f.Characteristic.IsUnique,
            ["inherited"] = f.Inherited,

            // CHR-6, CHR-8: the form asks the server which fields to show and require and what is computed.
            ["conditional"] = f.VisibleWhen is not null || f.RequiredWhen is not null,
            ["computed"] = f.Formula is not null,
            ["dependsOn"] = f.DependsOn,
        })
        .ToArray());

    private static string Widget(CharacteristicKind kind) => kind switch
    {
        CharacteristicKind.String => "text",
        CharacteristicKind.Integer => "integer",
        CharacteristicKind.Decimal => "decimal",
        CharacteristicKind.Boolean => "checkbox",
        CharacteristicKind.Date => "date",
        CharacteristicKind.Dictionary => "select",
        CharacteristicKind.MultiDictionary => "multiselect",
        _ => "money",
    };

    private static string Key(FormSection section) => section switch
    {
        FormSection.Client => "client",
        FormSection.Items => "items",
        FormSection.Terms => "terms",
        FormSection.Participants => "participants",
        FormSection.Files => "files",
        _ => "extra",
    };

    private static string AssetDef(AssetSchemaInfo schema) => $"asset_{schema.Code}";

    private static JsonArray Fields(params JsonObject[] fields) => new(fields.Cast<JsonNode>().ToArray());

    private static JsonArray Array(IEnumerable<string> values) => new(values.Select(v => (JsonNode)JsonValue.Create(v)).ToArray());

    private static decimal? Step(int? scale)
    {
        if (scale is not { } digits)
        {
            return null;
        }

        var step = 1m;
        for (var i = 0; i < digits; i++)
        {
            step /= 10;
        }

        return step;
    }

    private static void Set(JsonObject schema, string key, decimal? value)
    {
        if (value is { } number)
        {
            schema[key] = number;
        }
    }

    private static void Set(JsonObject schema, string key, int? value)
    {
        if (value is { } number)
        {
            schema[key] = number;
        }
    }
}
