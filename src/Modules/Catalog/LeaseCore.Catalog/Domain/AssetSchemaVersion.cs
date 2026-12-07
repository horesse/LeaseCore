using System.Text.RegularExpressions;
using LeaseCore.Catalog.Contracts;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Catalog.Domain;

public enum SchemaStatus
{
    Draft = 1,
    Published = 2,
}

/// <summary>
/// One characteristic of a schema version (CHR-2): order, whether it is required and the group it is shown in.
/// <see cref="Inherited"/> items were copied from the parent's published schema when this version was published.
/// </summary>
/// <param name="VisibleWhen">CHR-6: a Boolean formula over the item's characteristics; the field is shown and kept only when it holds.</param>
/// <param name="RequiredWhen">CHR-6: a Boolean formula; the field is required when it holds, e.g. «Моточасы» when «Б/у» = да.</param>
/// <param name="Formula">CHR-8: the value is computed by this formula and not typed, e.g. «Возраст» = year([app.date]) − «Год выпуска».</param>
/// <param name="DependsOn">CHR-6: code of a dictionary characteristic of the schema; the value's entry must be a child of the entry chosen there (марка → модель).</param>
public sealed record SchemaItem(
    long CharacteristicId,
    string Code,
    int Order,
    bool Required,
    string? Group,
    bool Inherited = false,
    string? VisibleWhen = null,
    string? RequiredWhen = null,
    string? Formula = null,
    string? DependsOn = null);

/// <summary>
/// A version of an asset type's characteristic set (CHR-3): a draft is edited, then published and frozen.
/// Objects keep the id of the version they were filled in by. On publish the parent's published items are
/// copied in, so a published version is self-contained and does not change when the parent does.
/// </summary>
public sealed partial class AssetSchemaVersion
{
    private AssetSchemaVersion()
    {
    }

    public long Id { get; private set; }

    public long AssetTypeId { get; private set; }

    public int Number { get; private set; }

    public SchemaStatus Status { get; private set; }

    public DateTimeOffset? PublishedAt { get; private set; }

    /// <summary>Own items while a draft; own plus inherited items once published.</summary>
    public List<SchemaItem> Items { get; private set; } = [];

    public AssetOperationsConfiguration? Operations { get; private set; }

    /// <summary>A new draft starts from the own items of the previous version, without archived characteristics.</summary>
    public static AssetSchemaVersion Draft(
        AssetType type, int number, IEnumerable<SchemaItem> items, IReadOnlyDictionary<long, CharacteristicDefinition> definitions,
        AssetOperationsConfiguration? operations = null) => new()
        {
            AssetTypeId = type.Id,
            Number = number,
            Status = SchemaStatus.Draft,
            Operations = operations,
            Items = items.Where(i => !i.Inherited && !definitions[i.CharacteristicId].IsArchived)
            .Select((item, index) => item with { Order = index + 1 })
            .ToList(),
        };

    public void SetOperations(AssetOperationsConfiguration operations)
    {
        EnsureDraft();
        if (!Enum.IsDefined(operations.Inspection) || operations.InsuranceRequired && !operations.Insurance
            || operations.TechnicalInspection && !operations.Registration || operations.InspectionIntervalMonths is < 1 or > 120)
            throw new DomainException("Проверьте применимость операций по виду имущества.");

        var fields = operations.PolicyFields ?? [];
        if (fields.Count > 30 || fields.Any(f => f is null || !FieldCode().IsMatch(f.Code ?? "")
            || string.IsNullOrWhiteSpace(f.Name) || f.Name.Trim().Length > 120 || !Enum.IsDefined(f.Kind))
            || fields.Select(f => f.Code).Distinct(StringComparer.Ordinal).Count() != fields.Count)
            throw new DomainException("Допустимо до 30 полей полиса с уникальными кодами и названиями до 120 символов.");

        Operations = operations with { PolicyFields = fields.Select(f => f with { Name = f.Name.Trim() }).ToList() };
    }

    /// <summary>Replaces the draft's own items. Codes and order are taken from the definitions.</summary>
    public void SetItems(IReadOnlyList<SchemaItem> items, IReadOnlyDictionary<long, CharacteristicDefinition> definitions)
    {
        EnsureDraft();
        var duplicate = items.GroupBy(i => i.CharacteristicId).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
        {
            throw new DomainException($"Характеристика «{definitions[duplicate.Key].Name}» указана дважды.");
        }

        foreach (var item in items)
        {
            var definition = definitions[item.CharacteristicId];
            if (definition.IsArchived)
            {
                throw new DomainException($"Характеристика «{definition.Name}» выведена из новых версий схемы.");
            }
        }

        Items = items
            .Select((item, index) => item with
            {
                Code = definitions[item.CharacteristicId].Code,
                Order = index + 1,
                Inherited = false,
                VisibleWhen = Blank(item.VisibleWhen),
                RequiredWhen = Blank(item.RequiredWhen),
                Formula = Blank(item.Formula),
                DependsOn = Blank(item.DependsOn),
            })
            .ToList();
    }

    /// <summary>
    /// Publishes the draft (CHR-3). <paramref name="inherited"/> are the items of the parent's latest published
    /// version, or empty for a root type.
    /// </summary>
    public void Publish(
        IReadOnlyList<SchemaItem> inherited, IReadOnlyDictionary<long, CharacteristicDefinition> definitions, DateTimeOffset now,
        AssetOperationsConfiguration? inheritedOperations = null)
    {
        EnsureDraft();
        var clash = Items.FirstOrDefault(own => inherited.Any(i => i.CharacteristicId == own.CharacteristicId));
        if (clash is not null)
        {
            throw new DomainException($"Характеристика «{definitions[clash.CharacteristicId].Name}» уже есть у родительского вида.");
        }

        var archived = Items.Select(i => definitions[i.CharacteristicId]).FirstOrDefault(d => d.IsArchived);
        if (archived is not null)
        {
            throw new DomainException($"Характеристика «{archived.Name}» выведена из новых версий схемы: уберите её из черновика.");
        }

        if (Items.Count == 0 && inherited.Count == 0)
        {
            throw new DomainException("В схеме нет ни одной характеристики.");
        }

        var items = inherited.Select(i => i with { Inherited = true })
            .Concat(Items)
            .Select((item, index) => item with { Order = index + 1 })
            .ToList();
        var problems = SchemaConditions.Check(items.Select(i => (i, definitions[i.CharacteristicId])).ToList());
        if (problems.Count > 0)
        {
            throw new DomainValidationException("Условия и формулы схемы с ошибками.", problems);
        }

        var operations = Operations ?? inheritedOperations ?? AssetOperationsConfiguration.General;
        if (operations.IdentifierCharacteristic is { } identifier && !items.Any(i => i.Code == identifier))
            throw new DomainException("Выберите идентификатор предмета из характеристик этой версии схемы.");
        Operations = operations;
        Items = items;
        foreach (var item in Items)
        {
            definitions[item.CharacteristicId].MarkInUse();
        }

        Status = SchemaStatus.Published;
        PublishedAt = now;
    }

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    [GeneratedRegex("^[a-z][a-z0-9_]{0,63}$")]
    private static partial Regex FieldCode();

    private void EnsureDraft()
    {
        if (Status != SchemaStatus.Draft)
        {
            throw new ConflictException($"Версия {Number} опубликована и не меняется: создайте новый черновик.");
        }
    }
}
