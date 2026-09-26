using System.Text.Json.Nodes;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Origination.Domain;
using LeaseCore.SharedKernel.Masking;
using Wolverine;

namespace LeaseCore.Origination.Checking;

/// <summary>
/// ORG-9 for dynamic characteristics: a characteristic definition flagged sensitive has its values masked when the
/// application is shown to a caller without <c>pii.read</c>, and a save from such a caller that sends the mask back
/// keeps the stored value instead of writing the mask.
/// </summary>
internal static class SensitiveCharacteristics
{
    public static async Task<ApplicationDocument> MaskAsync(IMessageBus bus, ApplicationDocument document, CancellationToken ct)
    {
        var sensitive = await CodesAsync(bus, document, ct);
        if (sensitive.Count == 0)
        {
            return document;
        }

        return document with
        {
            Items = document.ItemList.Select(item =>
            {
                if (item.SchemaVersionId is not { } schema || item.Characteristics is null || !sensitive.TryGetValue(schema, out var codes))
                {
                    return item;
                }

                var values = (JsonObject)item.Characteristics.DeepClone();
                foreach (var code in codes.Where(c => values[c] is not null))
                {
                    values[code] = Mask.Hidden;
                }

                return item with { Characteristics = values };
            }).ToList(),
        };
    }

    public static async Task<ApplicationDocument> KeepStoredAsync(IMessageBus bus, ApplicationDocument stored, ApplicationDocument incoming, CancellationToken ct)
    {
        var sensitive = await CodesAsync(bus, incoming, ct);
        if (sensitive.Count == 0)
        {
            return incoming;
        }

        return incoming with
        {
            Items = incoming.ItemList.Select((item, i) =>
            {
                if (item.SchemaVersionId is not { } schema || item.Characteristics is null || !sensitive.TryGetValue(schema, out var codes))
                {
                    return item;
                }

                var before = i < stored.ItemList.Count && stored.ItemList[i].SchemaVersionId == schema ? stored.ItemList[i].Characteristics : null;
                var values = (JsonObject)item.Characteristics.DeepClone();
                foreach (var code in codes.Where(c => values[c] is JsonValue v && v.TryGetValue<string>(out var s) && s == Mask.Hidden))
                {
                    values[code] = before?[code]?.DeepClone();
                }

                return item with { Characteristics = values };
            }).ToList(),
        };
    }

    private static async Task<Dictionary<long, HashSet<string>>> CodesAsync(IMessageBus bus, ApplicationDocument document, CancellationToken ct)
    {
        var ids = document.ItemList.Select(i => i.SchemaVersionId).OfType<long>().Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        var schemas = await bus.InvokeAsync<AssetSchemaVersions>(new GetAssetSchemaVersions(ids), ct);
        return schemas.Schemas
            .Where(s => s.SchemaVersionId is not null)
            .ToDictionary(
                s => s.SchemaVersionId!.Value,
                s => s.Fields.Where(f => f.Characteristic.IsSensitive).Select(f => f.Characteristic.Code).ToHashSet(StringComparer.Ordinal));
    }
}
