using System.Globalization;
using System.Text.Json.Nodes;
using LeaseCore.Catalog.Contracts;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Scoping;
using LeaseCore.SharedKernel.Security;

namespace LeaseCore.Search.Index;

/// <summary>SRC-2: how a characteristic value is compared; which operators fit depends on its type.</summary>
public enum FilterOperator
{
    Equals = 1,
    Range,
    In,
    Contains,
}

/// <summary>SRC-2: a filter on a characteristic of any item of the contract. Values are strings in invariant form (<c>2024-05-01</c>, <c>125.5</c>, <c>true</c>).</summary>
/// <param name="Value">For <see cref="FilterOperator.Equals"/> and <see cref="FilterOperator.Contains"/>.</param>
/// <param name="From">For <see cref="FilterOperator.Range"/>, inclusive; either end may be empty.</param>
/// <param name="To">For <see cref="FilterOperator.Range"/>, inclusive.</param>
/// <param name="Values">For <see cref="FilterOperator.In"/>.</param>
public sealed record CharacteristicFilter(
    string Code, FilterOperator Operator, string? Value = null, string? From = null, string? To = null, IReadOnlyList<string>? Values = null);

/// <summary>SRC-1, SRC-2, SRC-3: the contract register query.</summary>
/// <param name="Q">SRC-3: contract or application number, client name or UNP, VIN and other item values.</param>
/// <param name="ManagerId">Who concluded the contract (<c>sub</c>).</param>
/// <param name="Overdue">SRC-1: only contracts with an overdue amount on the account.</param>
/// <param name="Sort">One of <see cref="ContractQuery.SortFields"/>; by signing date when empty.</param>
public sealed record ContractSearchRequest(
    string? Q = null,
    IReadOnlyList<string>? Statuses = null,
    IReadOnlyList<long>? ProductIds = null,
    long? ClientId = null,
    string? ManagerId = null,
    DateOnly? SignedFrom = null,
    DateOnly? SignedTo = null,
    IReadOnlyList<CharacteristicFilter>? Characteristics = null,
    bool? Overdue = null,
    string? Sort = null,
    bool Descending = true,
    int Page = 1,
    int PageSize = 50);

/// <summary>
/// Builds the Elasticsearch query of the register. A pure function: every query gets the visibility filter of the
/// viewer (ORG-6: the owning unit's path is the viewer's path or below it; ORG-8: a partner sees its contracts only).
/// </summary>
public static class ContractQuery
{
    public const int MaxPageSize = 200;

    /// <summary>What the register sorts by: request name → index field.</summary>
    public static readonly IReadOnlyDictionary<string, string> SortFields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["signedOn"] = "signedOn",
        ["number"] = "number",
        ["client"] = "clientName",
        ["product"] = "productName",
        ["status"] = "status",
        ["cost"] = "cost",
        ["financed"] = "financed",
        ["overdue"] = "overdue",
    };

    public static JsonObject Build(ContractSearchRequest request, Viewer viewer, IReadOnlyDictionary<string, CharacteristicKind> kinds)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(viewer);
        var size = Math.Clamp(request.PageSize, 1, MaxPageSize);
        var page = Math.Max(request.Page, 1);
        if ((long)page * size > 10_000)
        {
            throw new DomainException("Так далеко реестр не листается: уточните фильтры.");
        }

        var filter = new JsonArray { Visibility(viewer) };
        if (request.Statuses is { Count: > 0 } statuses)
        {
            filter.Add(Terms("status", statuses.Select(s => (JsonNode?)s)));
        }

        if (request.ProductIds is { Count: > 0 } products)
        {
            filter.Add(Terms("productId", products.Select(p => (JsonNode?)p)));
        }

        if (request.ClientId is { } client)
        {
            filter.Add(Term("clientId", client));
        }

        if (!string.IsNullOrWhiteSpace(request.ManagerId))
        {
            filter.Add(Term("managerId", request.ManagerId));
        }

        if (request.SignedFrom is not null || request.SignedTo is not null)
        {
            filter.Add(Range("signedOn", Date(request.SignedFrom), Date(request.SignedTo)));
        }

        if (request.Overdue == true)
        {
            filter.Add(new JsonObject { ["range"] = new JsonObject { ["overdue"] = new JsonObject { ["gt"] = 0 } } });
        }

        foreach (var characteristic in request.Characteristics ?? [])
        {
            filter.Add(Characteristic(characteristic, kinds));
        }

        var query = new JsonObject { ["filter"] = filter };
        if (!string.IsNullOrWhiteSpace(request.Q))
        {
            query["must"] = new JsonArray { FullText(request.Q.Trim()) };
        }

        var sort = new JsonArray();
        var order = request.Descending ? "desc" : "asc";
        if (!string.IsNullOrWhiteSpace(request.Sort))
        {
            sort.Add(new JsonObject { [SortFields.TryGetValue(request.Sort, out var field) ? field : throw new DomainException($"По полю «{request.Sort}» реестр не сортируется.")] = order });
        }
        else if (!string.IsNullOrWhiteSpace(request.Q))
        {
            sort.Add("_score");
        }
        else
        {
            sort.Add(new JsonObject { ["signedOn"] = order });
        }

        sort.Add(new JsonObject { ["id"] = "desc" });
        return new JsonObject
        {
            ["from"] = (page - 1) * size,
            ["size"] = size,
            ["track_total_hits"] = true,
            ["query"] = new JsonObject { ["bool"] = query },
            ["sort"] = sort,
        };
    }

    /// <summary>
    /// ORG-6: a root the employee sees or below it (<c>1.2</c> and <c>1.2.*</c>, never <c>1.23</c>), for each root
    /// and each unit held alone (design A8); ORG-8: a partner by its id. Without roots nothing matches.
    /// </summary>
    public static JsonObject Visibility(Viewer viewer)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        if (viewer.PartnerId is { } partner)
        {
            return Term("partnerIds", partner);
        }

        var units = viewer.For(Permissions.ContractRead);
        if (units.IsEmpty)
        {
            return new JsonObject { ["match_none"] = new JsonObject() };
        }

        var should = new JsonArray();
        foreach (var root in units.Roots)
        {
            should.Add(Term("ownerUnitPath", root));
            should.Add(new JsonObject { ["prefix"] = new JsonObject { ["ownerUnitPath"] = root + "." } });
        }

        // A unit held without the units below it (design A8): its own contracts only.
        foreach (var exact in units.Exact)
        {
            should.Add(Term("ownerUnitPath", exact.Path));
        }

        return new JsonObject { ["bool"] = new JsonObject { ["should"] = should, ["minimum_should_match"] = 1 } };
    }

    private static JsonObject FullText(string q)
    {
        var lower = q.ToLowerInvariant();
        var should = new JsonArray
        {
            Boost(Term("number", lower), 20),
            Boost(Term("applicationNumber", lower), 10),
            Boost(Term("clientUnp", lower), 10),
            Boost(Term("keywords", lower), 10),
            new JsonObject { ["prefix"] = new JsonObject { ["number"] = new JsonObject { ["value"] = lower, ["boost"] = 5 } } },
            new JsonObject
            {
                ["multi_match"] = new JsonObject
                {
                    ["query"] = q,
                    ["fields"] = new JsonArray("number.text", "applicationNumber.text", "clientName.text^3", "productName.text", "assetTypes.text", "keywords.text"),
                    ["operator"] = "and",
                },
            },
        };
        if (lower.Length >= 3)
        {
            // A VIN or a number is often searched by its tail: «…123456».
            var pattern = "*" + EscapeWildcard(lower) + "*";
            should.Add(new JsonObject { ["wildcard"] = new JsonObject { ["keywords"] = new JsonObject { ["value"] = pattern, ["boost"] = 2 } } });
            should.Add(new JsonObject { ["wildcard"] = new JsonObject { ["number"] = new JsonObject { ["value"] = pattern, ["boost"] = 2 } } });
        }

        return new JsonObject { ["bool"] = new JsonObject { ["should"] = should, ["minimum_should_match"] = 1 } };
    }

    private static JsonObject Characteristic(CharacteristicFilter filter, IReadOnlyDictionary<string, CharacteristicKind> kinds)
    {
        if (!kinds.TryGetValue(filter.Code, out var kind))
        {
            throw new DomainException($"Характеристики «{filter.Code}» нет в каталоге или по ней нельзя искать.");
        }

        var (field, parse) = kind switch
        {
            CharacteristicKind.Integer or CharacteristicKind.Decimal or CharacteristicKind.Money => ("num", (Func<string, JsonNode?>)(v => Number(v, filter.Code))),
            CharacteristicKind.Boolean => ("bool", v => bool.TryParse(v, out var b) ? b : throw Invalid(filter.Code, v)),
            CharacteristicKind.Date => ("date", v => DateOnly.TryParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : throw Invalid(filter.Code, v)),
            CharacteristicKind.Dictionary or CharacteristicKind.MultiDictionary => ("ref", v => v),
            _ => ("str", v => v.ToLowerInvariant()),
        };
        var path = "characteristics." + field;

        JsonObject condition = (filter.Operator, kind) switch
        {
            (FilterOperator.Equals, _) => Term(path, parse(Required(filter.Value, filter.Code))),
            (FilterOperator.In, not CharacteristicKind.Boolean and not CharacteristicKind.Date) when filter.Values is { Count: > 0 } values =>
                Terms(path, values.Select(parse)),
            (FilterOperator.In, not CharacteristicKind.Boolean and not CharacteristicKind.Date) =>
                throw new DomainException($"Для «{filter.Code}» укажите хотя бы одно значение списка."),
            (FilterOperator.Range, CharacteristicKind.Integer or CharacteristicKind.Decimal or CharacteristicKind.Money or CharacteristicKind.Date)
                when filter.From is not null || filter.To is not null =>
                Range(path, filter.From is { } from ? parse(from) : null, filter.To is { } to ? parse(to) : null),
            (FilterOperator.Range, CharacteristicKind.Integer or CharacteristicKind.Decimal or CharacteristicKind.Money or CharacteristicKind.Date) =>
                throw new DomainException($"Для «{filter.Code}» укажите начало или конец диапазона."),
            (FilterOperator.Contains, CharacteristicKind.String) => new JsonObject
            {
                ["wildcard"] = new JsonObject
                {
                    [path] = new JsonObject { ["value"] = "*" + EscapeWildcard(Required(filter.Value, filter.Code).ToLowerInvariant()) + "*" },
                },
            },
            _ => throw new DomainException($"Оператор «{Describe(filter.Operator)}» не подходит для характеристики «{filter.Code}»."),
        };

        return new JsonObject
        {
            ["nested"] = new JsonObject
            {
                ["path"] = "characteristics",
                ["query"] = new JsonObject
                {
                    ["bool"] = new JsonObject { ["filter"] = new JsonArray { Term("characteristics.code", filter.Code), condition } },
                },
            },
        };
    }

    private static string Describe(FilterOperator op) => op switch
    {
        FilterOperator.Equals => "равно",
        FilterOperator.Range => "диапазон",
        FilterOperator.In => "в списке",
        FilterOperator.Contains => "содержит",
        _ => op.ToString(),
    };

    private static string Required(string? value, string code) =>
        string.IsNullOrWhiteSpace(value) ? throw new DomainException($"Для «{code}» укажите значение.") : value.Trim();

    private static JsonNode Number(string value, string code) =>
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var number) ? JsonValue.Create(number) : throw Invalid(code, value);

    private static DomainException Invalid(string code, string value) => new($"Значение «{value}» не подходит для характеристики «{code}».");

    private static string EscapeWildcard(string value) => value
        .Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("*", "\\*", StringComparison.Ordinal)
        .Replace("?", "\\?", StringComparison.Ordinal);

    private static string? Date(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static JsonObject Boost(JsonObject term, int boost)
    {
        var (field, value) = term["term"]!.AsObject().Single();
        return new JsonObject { ["term"] = new JsonObject { [field] = new JsonObject { ["value"] = value?.DeepClone(), ["boost"] = boost } } };
    }

    private static JsonObject Term(string field, JsonNode? value) => new() { ["term"] = new JsonObject { [field] = value } };

    private static JsonObject Terms(string field, IEnumerable<JsonNode?> values) => new() { ["terms"] = new JsonObject { [field] = new JsonArray([.. values]) } };

    private static JsonObject Range(string field, JsonNode? from, JsonNode? to)
    {
        var range = new JsonObject();
        if (from is not null)
        {
            range["gte"] = from;
        }

        if (to is not null)
        {
            range["lte"] = to;
        }

        return new JsonObject { ["range"] = new JsonObject { [field] = range } };
    }
}
