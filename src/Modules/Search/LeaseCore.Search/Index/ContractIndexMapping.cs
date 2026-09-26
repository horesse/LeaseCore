using System.Text.Json.Nodes;
using LeaseCore.Billing.Contracts;
using LeaseCore.Contracts.Contracts;

namespace LeaseCore.Search.Index;

/// <summary>
/// The contract index (section «Архитектура и стек»: one index on contracts, characteristics as a nested field with
/// typed subfields). A change of the mapping is a new index name: the projection is rebuilt from PostgreSQL on start.
/// </summary>
public static class ContractIndexMapping
{
    public const string Name = "contracts-v2";

    public static JsonObject Definition() => new()
    {
        ["settings"] = new JsonObject
        {
            ["number_of_shards"] = 1,
            ["number_of_replicas"] = 0,
            ["analysis"] = new JsonObject
            {
                ["normalizer"] = new JsonObject { ["lower"] = new JsonObject { ["type"] = "custom", ["filter"] = new JsonArray("lowercase") } },
            },
        },
        ["mappings"] = new JsonObject
        {
            ["dynamic"] = "strict",
            ["properties"] = new JsonObject
            {
                ["id"] = Type("long"),
                ["number"] = Keyword(text: true),
                ["status"] = Type("keyword"),
                ["compliance"] = Type("keyword"),
                ["signedOn"] = Type("date"),
                ["productId"] = Type("long"),
                ["productName"] = Keyword(text: true),
                ["clientId"] = Type("long"),
                ["clientName"] = Keyword(text: true),
                ["clientUnp"] = Keyword(),
                ["applicationId"] = Type("long"),
                ["applicationNumber"] = Keyword(text: true),
                ["currency"] = Type("keyword"),
                ["cost"] = Money(),
                ["financed"] = Money(),
                ["termMonths"] = Type("integer"),
                ["managerId"] = Type("keyword"),
                ["managerName"] = Keyword(text: true),
                ["ownerUnitId"] = Type("long"),
                ["ownerUnitPath"] = Type("keyword"),
                ["partnerIds"] = Type("long"),
                ["assetTypes"] = Keyword(text: true),

                // SRC-1: the overdue amount and the advance of the contract account (Billing), for the register.
                ["overdue"] = Money(),
                ["overdueSince"] = Type("date"),
                ["advance"] = Money(),

                // SRC-3: every non-sensitive string value (VIN, serial numbers) and dictionary name, for the full-text search.
                ["keywords"] = Keyword(text: true),
                ["characteristics"] = new JsonObject
                {
                    ["type"] = "nested",
                    ["properties"] = new JsonObject
                    {
                        ["item"] = Type("integer"),
                        ["code"] = Type("keyword"),
                        ["str"] = Keyword(),
                        ["num"] = Type("double"),
                        ["bool"] = Type("boolean"),
                        ["date"] = Type("date"),
                        ["ref"] = Type("keyword"),
                        ["display"] = Type("text"),
                    },
                },
            },
        },
    };

    /// <summary>The document as indexed: the projection, the account's overdue amount and advance, and the full-text field.</summary>
    public static JsonObject Document(ContractSearchDocument contract, AccountSummary? account)
    {
        var document = (JsonObject)System.Text.Json.JsonSerializer.SerializeToNode(contract, ElasticsearchClient.Json)!;
        document["overdue"] = account?.Overdue ?? 0;
        document["overdueSince"] = account?.OverdueSince?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        document["advance"] = account?.Advance ?? 0;
        document["keywords"] = new JsonArray(contract.Characteristics
            .SelectMany(c => new[] { c.Str, c.Display })
            .OfType<string>()
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(s => (JsonNode)JsonValue.Create(s))
            .ToArray());
        return document;
    }

    private static JsonObject Type(string type) => new() { ["type"] = type };

    /// <summary>Money is a decimal in the source; the index keeps cents for sorting and ranges.</summary>
    private static JsonObject Money() => new() { ["type"] = "scaled_float", ["scaling_factor"] = 100 };

    /// <summary>A case-insensitive keyword, with a full-text subfield <c>.text</c> when asked.</summary>
    private static JsonObject Keyword(bool text = false)
    {
        var field = new JsonObject { ["type"] = "keyword", ["normalizer"] = "lower" };
        if (text)
        {
            field["fields"] = new JsonObject { ["text"] = Type("text") };
        }

        return field;
    }
}
