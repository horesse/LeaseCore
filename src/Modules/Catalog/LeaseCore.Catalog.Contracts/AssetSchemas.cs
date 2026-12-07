namespace LeaseCore.Catalog.Contracts;

/// <summary>Value type of a characteristic (CHR-1), mirrored for other modules.</summary>
public enum CharacteristicKind
{
    String = 1,
    Integer,
    Decimal,
    Boolean,
    Date,
    Dictionary,
    MultiDictionary,
    Money,
}

/// <summary>A characteristic definition with its validation rules, as other modules see it.</summary>
public sealed record CharacteristicInfo(
    long Id,
    string Code,
    string Name,
    CharacteristicKind Type,
    string? DictionaryCode,
    string? Unit,
    string? Hint,
    bool IsSensitive,
    bool IsArchived,
    int? MinLength,
    int? MaxLength,
    string? Pattern,
    decimal? Min,
    decimal? Max,
    int? Scale,
    bool IsUnique = false);

/// <param name="VisibleWhen">CHR-6: Boolean formula; the field is shown only when it holds.</param>
/// <param name="RequiredWhen">CHR-6: Boolean formula; the field is required when it holds.</param>
/// <param name="Formula">CHR-8: the value is computed, not typed.</param>
/// <param name="DependsOn">CHR-6: the dictionary characteristic whose entry is the parent of this one's entries.</param>
public sealed record SchemaFieldInfo(
    CharacteristicInfo Characteristic,
    int Order,
    bool Required,
    string? Group,
    bool Inherited,
    string? VisibleWhen = null,
    string? RequiredWhen = null,
    string? Formula = null,
    string? DependsOn = null);

/// <param name="SchemaVersionId">Latest published schema version, <c>null</c> while the type has none.</param>
public sealed record AssetSchemaInfo(
    long AssetTypeId, string Code, string Name, long? SchemaVersionId, int? SchemaVersion, IReadOnlyList<SchemaFieldInfo> Fields,
    AssetOperationsConfiguration? Operations = null);

/// <summary>
/// Query (Wolverine mediator): asset types with the fields of their latest published schema version, e.g. for a
/// product's application form. Unknown ids are left out of the answer.
/// </summary>
public sealed record GetPublishedAssetSchemas(IReadOnlyList<long> AssetTypeIds);

public sealed record PublishedAssetSchemas(IReadOnlyList<AssetSchemaInfo> Schemas);

/// <summary>Query (Wolverine mediator): characteristic definitions by id. Unknown ids are left out of the answer.</summary>
public sealed record GetCharacteristics(IReadOnlyList<long> Ids);

public sealed record CharacteristicsInfo(IReadOnlyList<CharacteristicInfo> Characteristics);

/// <summary>
/// Query (Wolverine mediator): every characteristic definition, archived ones included, ordered by code. The tag
/// catalog of print templates (DOC-2) and the characteristic filters of the contract register (SRC-2) are built from it.
/// </summary>
public sealed record GetAllCharacteristics;

/// <summary>
/// CTR-1: query (Wolverine mediator) for the schema versions objects were filled in by (CHR-3), published or not,
/// with the fields of each version. A contract snapshot takes the characteristic names from here. Unknown ids are
/// left out of the answer.
/// </summary>
public sealed record GetAssetSchemaVersions(IReadOnlyList<long> SchemaVersionIds);

public sealed record AssetSchemaVersions(IReadOnlyList<AssetSchemaInfo> Schemas);

/// <summary>
/// Query (Wolverine mediator): the characteristics that take their values from a dictionary, archived ones included.
/// The dictionary's «Где используется» and the check before deleting it are built from it (вне ТЗ).
/// </summary>
public sealed record GetDictionaryCharacteristics(string DictionaryCode);

public sealed record DictionaryCharacteristics(IReadOnlyList<DictionaryCharacteristicUse> Characteristics);

/// <param name="IsInUse">A published schema version includes the characteristic, so documents may hold its values.</param>
/// <param name="AssetTypes">Names of the asset types whose schema versions include the characteristic.</param>
public sealed record DictionaryCharacteristicUse(
    long Id, string Code, string Name, bool IsArchived, bool IsInUse, IReadOnlyList<string> AssetTypes);
