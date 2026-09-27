using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LeaseCore.Products.Domain;

namespace LeaseCore.Products.Formulas;

/// <param name="Path">Where, e.g. <c>terms.rate.value</c> or <c>rules[old_advance].constraint</c>.</param>
/// <param name="Before">The old value as JSON text; <c>null</c> when it was added.</param>
/// <param name="After">The new value as JSON text; <c>null</c> when it was removed.</param>
public sealed record VersionChange(string Path, string? Before, string? After);

/// <summary>
/// PRD-6: what changed between two versions of a product: parameters, form and rules, field by field. Rules are
/// matched by code and extra fields by characteristic, so a reorder is not a change of every line. Pure.
/// </summary>
public static class ProductDiff
{
    // Values are shown to people, so «>=» and Cyrillic stay as they are; nothing here is embedded in HTML or a script.
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static IReadOnlyList<VersionChange> Compare(ProductVersion before, ProductVersion after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var left = Flatten(before);
        var right = Flatten(after);
        return left.Keys.Union(right.Keys, StringComparer.Ordinal)
            .Select(path => new VersionChange(path, left.GetValueOrDefault(path), right.GetValueOrDefault(path)))
            .Where(c => c.Before != c.After)
            .OrderBy(c => Section(c.Path))
            .ThenBy(c => c.Path, StringComparer.Ordinal)
            .ToList();
    }

    private static int Section(string path) => path.StartsWith("terms.", StringComparison.Ordinal) ? 0 : path.StartsWith("form.", StringComparison.Ordinal) ? 1 : 2;

    private static Dictionary<string, string> Flatten(ProductVersion version)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        Walk("terms", JsonSerializer.SerializeToNode(version.Terms, Options), values);
        var form = JsonSerializer.SerializeToNode(version.Form, Options)!.AsObject();
        foreach (var (key, node) in form)
        {
            if (key == "extraFields" && node is JsonArray fields)
            {
                foreach (var field in fields.OfType<JsonObject>())
                {
                    Walk($"form.extraFields[{field["characteristicId"]}]", field, values);
                }
            }
            else if (key == "sections" && node is JsonArray sections)
            {
                foreach (var section in sections.OfType<JsonObject>())
                {
                    Walk($"form.sections[{section["section"]?.GetValue<string>()}]", section, values);
                }
            }
            else
            {
                Walk($"form.{key}", node, values);
            }
        }

        foreach (var rule in version.Rules)
        {
            Walk($"rules[{rule.Code}]", JsonSerializer.SerializeToNode(rule, Options), values);
        }

        return values;
    }

    /// <summary>Objects are walked into; arrays of values and scalars are one line each.</summary>
    private static void Walk(string path, JsonNode? node, Dictionary<string, string> values)
    {
        if (node is JsonObject obj)
        {
            foreach (var (key, child) in obj)
            {
                Walk($"{path}.{key}", child, values);
            }

            return;
        }

        if (node is not null)
        {
            values[path] = node.ToJsonString(Options);
        }
    }
}
