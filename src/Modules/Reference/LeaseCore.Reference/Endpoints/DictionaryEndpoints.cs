using FluentValidation;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Documents;
using LeaseCore.Infrastructure.Web;
using LeaseCore.Products.Contracts;
using LeaseCore.Reference.Domain;
using LeaseCore.Reference.Persistence;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Wolverine;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Reference.Endpoints;

/// <param name="Fields">Design R4: the fields of the entries beyond code, name and period.</param>
public sealed record DictionaryDto(
    long Id, string Code, string Name, string? Description, bool IsSystem, bool IsHierarchical, bool IsArchived, IReadOnlyList<DictionaryField> Fields)
{
    internal static DictionaryDto From(ReferenceDictionary d) => new(d.Id, d.Code, d.Name, d.Description, d.IsSystem, d.IsHierarchical, d.IsArchived, d.Fields);
}

/// <param name="Characteristics">Characteristics that take their values from the dictionary, archived ones included.</param>
/// <param name="Products">Products whose formulas read the dictionary with <c>lookup()</c> (FRM-10).</param>
/// <param name="CanDelete">A user dictionary nothing refers to.</param>
public sealed record DictionaryUsageDto(
    int EntryCount, IReadOnlyList<DictionaryCharacteristicUse> Characteristics, IReadOnlyList<DictionaryLookupUse> Products, bool CanDelete);

/// <param name="Value">FRM-10: the row's coefficient for <c>lookup()</c>, if any.</param>
/// <param name="Attributes">Design R4: the values of the dictionary's fields by field key.</param>
/// <param name="Synonyms">Other names the entry is found by, comma-separated.</param>
public sealed record EntryDto(
    long Id, string Code, string Name, int SortOrder, long? ParentId, DateOnly ValidFrom, DateOnly? ValidTo, decimal? Value,
    IReadOnlyDictionary<string, string> Attributes, string? Synonyms)
{
    internal static EntryDto From(DictionaryEntry e) =>
        new(e.Id, e.Code, e.Name, e.SortOrder, e.ParentId, e.ValidFrom, e.ValidTo, e.Value, e.AttributeValues, e.Synonyms);
}

/// <summary>Design R4: what refers to an entry; for now open contracts through the characteristics on the dictionary.</summary>
public sealed record EntryUsageDto(int Contracts);

/// <summary>Design R4, «Загрузить из Excel»: what the import did, and the rows it skipped with the reason.</summary>
public sealed record EntryImportResult(int Added, int Updated, IReadOnlyList<EntryImportError> Errors);

public sealed record EntryImportError(int Row, string Message);

public sealed record CreateDictionaryRequest(string Code, string Name, bool IsHierarchical, IReadOnlyList<DictionaryFieldInput>? Fields = null);

/// <param name="Fields">The fields as they should be; none leaves them as they are.</param>
public sealed record UpdateDictionaryRequest(string Name, string? Description, IReadOnlyList<DictionaryFieldInput>? Fields = null);

public sealed record CreateEntryRequest(
    string Code, string Name, int SortOrder, DateOnly ValidFrom, DateOnly? ValidTo, long? ParentId, decimal? Value = null,
    IReadOnlyDictionary<string, string?>? Attributes = null, string? Synonyms = null);

/// <param name="ValidFrom">A new start of the period; none keeps it.</param>
/// <param name="Attributes">The values of the fields; none keeps them.</param>
public sealed record UpdateEntryRequest(
    string Name, int SortOrder, decimal? Value = null, IReadOnlyDictionary<string, string?>? Attributes = null, string? Synonyms = null, DateOnly? ValidFrom = null);

public sealed record CloseEntryRequest(DateOnly ValidTo);

public sealed class CreateDictionaryRequestValidator : AbstractValidator<CreateDictionaryRequest>
{
    public CreateDictionaryRequestValidator()
    {
        RuleFor(r => r.Code).NotEmpty().MaximumLength(64);
        RuleFor(r => r.Name).NotEmpty().MaximumLength(200);
    }
}

public sealed class UpdateDictionaryRequestValidator : AbstractValidator<UpdateDictionaryRequest>
{
    public UpdateDictionaryRequestValidator()
    {
        RuleFor(r => r.Name).NotEmpty().MaximumLength(200);
        RuleFor(r => r.Description).MaximumLength(1000);
    }
}

public sealed class CreateEntryRequestValidator : AbstractValidator<CreateEntryRequest>
{
    public CreateEntryRequestValidator()
    {
        RuleFor(r => r.Code).NotEmpty().MaximumLength(64);
        RuleFor(r => r.Name).NotEmpty().MaximumLength(400);
        RuleFor(r => r.ValidTo).GreaterThan(r => r.ValidFrom).When(r => r.ValidTo is not null)
            .WithMessage("Дата окончания должна быть позже даты начала.");
    }
}

/// <summary>
/// REF-1 and REF-2: dictionaries and their dated entries. Read by all staff, edited by the NSI admin. Renaming,
/// archiving and deleting a user dictionary are вне ТЗ.
/// </summary>
[Tags("Reference data")]
public static class DictionaryEndpoints
{
    private const long MaxImportBytes = 5 * 1024 * 1024;

    [NonTransactional]
    [WolverineGet("/api/dictionaries")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<IEnumerable<DictionaryDto>> List(ReferenceDbContext db, CancellationToken ct) =>
        (await db.Dictionaries.AsNoTracking().OrderBy(d => d.Name).ToListAsync(ct)).Select(DictionaryDto.From);

    [WolverinePost("/api/dictionaries")]
    [Authorize(Policy = Policies.ReferenceWrite)]
    public static async Task<Created<DictionaryDto>> Create(
        CreateDictionaryRequest request, ReferenceDbContext db, CancellationToken ct)
    {
        var dictionary = ReferenceDictionary.Create(request.Code, request.Name, request.IsHierarchical);
        if (await db.Dictionaries.AnyAsync(d => d.Code == dictionary.Code, ct))
        {
            throw new ConflictException($"Справочник с кодом «{dictionary.Code}» уже есть.");
        }

        await SetFieldsAsync(dictionary, request.Fields, db, ct);

        db.Dictionaries.Add(dictionary);
        await db.SaveChangesAsync(ct);
        return TypedResults.Created($"/api/dictionaries/{dictionary.Code}", DictionaryDto.From(dictionary));
    }

    [NonTransactional]
    [WolverineGet("/api/dictionaries/{code}")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<Results<Ok<DictionaryDto>, NotFound>> Get(string code, ReferenceDbContext db, CancellationToken ct) =>
        await db.Dictionaries.AsNoTracking().SingleOrDefaultAsync(d => d.Code == code, ct) is { } dictionary
            ? TypedResults.Ok(DictionaryDto.From(dictionary))
            : TypedResults.NotFound();

    // The code is what characteristics and formulas refer to, so only the name and the description change.
    [WolverinePut("/api/dictionaries/{code}")]
    [Authorize(Policy = Policies.ReferenceWrite)]
    public static async Task<Results<Ok<DictionaryDto>, NotFound>> Update(
        string code, UpdateDictionaryRequest request, ReferenceDbContext db, CancellationToken ct)
    {
        var dictionary = await db.Dictionaries.SingleOrDefaultAsync(d => d.Code == code, ct);
        if (dictionary is null)
        {
            return TypedResults.NotFound();
        }

        if (!dictionary.IsSystem || dictionary.Name != request.Name.Trim() || dictionary.Description != request.Description)
        {
            dictionary.Rename(request.Name, request.Description);
        }

        await SetFieldsAsync(dictionary, request.Fields, db, ct);
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(DictionaryDto.From(dictionary));
    }

    [NonTransactional]
    [WolverineGet("/api/dictionaries/{code}/usage")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<Results<Ok<DictionaryUsageDto>, NotFound>> Usage(
        string code, ReferenceDbContext db, IMessageBus bus, CancellationToken ct)
    {
        var dictionary = await db.Dictionaries.AsNoTracking().SingleOrDefaultAsync(d => d.Code == code, ct);
        return dictionary is null ? TypedResults.NotFound() : TypedResults.Ok(await UsageAsync(dictionary, db, bus, ct));
    }

    // A used dictionary is withdrawn from new characteristics instead of being deleted, like a characteristic (CHR-5).
    [WolverinePost("/api/dictionaries/{code}/archive")]
    [Authorize(Policy = Policies.ReferenceWrite)]
    public static Task<Results<Ok<DictionaryDto>, NotFound>> Archive(string code, ReferenceDbContext db, CancellationToken ct) =>
        SetArchived(code, true, db, ct);

    [WolverinePost("/api/dictionaries/{code}/restore")]
    [Authorize(Policy = Policies.ReferenceWrite)]
    public static Task<Results<Ok<DictionaryDto>, NotFound>> Restore(string code, ReferenceDbContext db, CancellationToken ct) =>
        SetArchived(code, false, db, ct);

    // Only while nothing refers to the code: characteristics (and through them documents) and lookup() in formulas.
    [WolverineDelete("/api/dictionaries/{code}")]
    [Authorize(Policy = Policies.ReferenceWrite)]
    public static async Task<Results<NoContent, NotFound>> Delete(
        string code, ReferenceDbContext db, IMessageBus bus, CancellationToken ct)
    {
        var dictionary = await db.Dictionaries.SingleOrDefaultAsync(d => d.Code == code, ct);
        if (dictionary is null)
        {
            return TypedResults.NotFound();
        }

        var usage = await UsageAsync(dictionary, db, bus, ct);
        dictionary.EnsureCanBeDeleted(
        [
            .. usage.Characteristics.Select(c => $"характеристика «{c.Name}»"),
            .. usage.Products.Select(p => $"формулы продукта «{p.Name}»"),
        ]);

        // Children first: an entry's parent is an entry of the same dictionary. All saves share the request's transaction.
        var entries = await db.Entries.Where(e => e.DictionaryId == dictionary.Id).ToListAsync(ct);
        foreach (var level in Levels(entries).Reverse())
        {
            db.Entries.RemoveRange(level);
            await db.SaveChangesAsync(ct);
        }

        db.Dictionaries.Remove(dictionary);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    // Entries valid on a date (default: all periods). The date filter is what forms and validation (CHR-4) use.
    [NonTransactional]
    [WolverineGet("/api/dictionaries/{code}/entries")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<Results<Ok<List<EntryDto>>, NotFound>> Entries(
        string code, DateOnly? onDate, ReferenceDbContext db, CancellationToken ct)
    {
        var dictionary = await db.Dictionaries.AsNoTracking().SingleOrDefaultAsync(d => d.Code == code, ct);
        if (dictionary is null)
        {
            return TypedResults.NotFound();
        }

        var query = db.Entries.AsNoTracking().Where(e => e.DictionaryId == dictionary.Id);
        if (onDate is { } date)
        {
            query = query.Where(e => e.ValidFrom <= date && (e.ValidTo == null || date < e.ValidTo));
        }

        var entries = await query.OrderBy(e => e.SortOrder).ThenBy(e => e.Name).ThenBy(e => e.ValidFrom).ToListAsync(ct);
        return TypedResults.Ok(entries.Select(EntryDto.From).ToList());
    }

    [WolverinePost("/api/dictionaries/{code}/entries")]
    [Authorize(Policy = Policies.ReferenceWrite)]
    public static async Task<Results<Created<EntryDto>, NotFound>> CreateEntry(
        string code, CreateEntryRequest request, ReferenceDbContext db, CancellationToken ct)
    {
        var dictionary = await db.Dictionaries.SingleOrDefaultAsync(d => d.Code == code, ct);
        if (dictionary is null)
        {
            return TypedResults.NotFound();
        }

        var parent = request.ParentId is { } parentId
            ? await db.Entries.SingleOrDefaultAsync(e => e.Id == parentId, ct)
                ?? throw new NotFoundException($"Родительская запись {parentId} не найдена.")
            : null;
        var sameCode = await db.Entries.Where(e => e.DictionaryId == dictionary.Id && e.Code == request.Code.Trim()).ToListAsync(ct);

        var entry = DictionaryEntry.Create(
            dictionary, request.Code, request.Name, request.SortOrder, request.ValidFrom, request.ValidTo, parent, sameCode, request.Value);
        entry.SetDetails(await CheckAttributesAsync(dictionary, request.Attributes, db, ct), request.Synonyms);
        db.Entries.Add(entry);
        await db.SaveChangesAsync(ct);
        return TypedResults.Created($"/api/dictionaries/{code}/entries/{entry.Id}", EntryDto.From(entry));
    }

    [WolverinePut("/api/dictionaries/{code}/entries/{id:long}")]
    [Authorize(Policy = Policies.ReferenceWrite)]
    public static async Task<Results<Ok<EntryDto>, NotFound>> UpdateEntry(
        string code, long id, UpdateEntryRequest request, ReferenceDbContext db, CancellationToken ct)
    {
        var entry = await FindEntryAsync(db, code, id, ct);
        if (entry is null)
        {
            return TypedResults.NotFound();
        }

        entry.Rename(request.Name, request.SortOrder, request.Value);
        if (request.ValidFrom is { } from && from != entry.ValidFrom)
        {
            entry.MoveStart(from, await SameCodeAsync(db, entry, ct));
        }

        if (request.Attributes is not null || request.Synonyms is not null)
        {
            var dictionary = await db.Dictionaries.AsNoTracking().SingleAsync(d => d.Id == entry.DictionaryId, ct);
            entry.SetDetails(
                request.Attributes is null ? entry.AttributeValues.ToDictionary() : await CheckAttributesAsync(dictionary, request.Attributes, db, ct),
                request.Synonyms ?? entry.Synonyms);
        }

        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(EntryDto.From(entry));
    }

    // Design R4, «Вернуть из архива»: the period is open again.
    [WolverinePost("/api/dictionaries/{code}/entries/{id:long}/reopen")]
    [Authorize(Policy = Policies.ReferenceWrite)]
    public static async Task<Results<Ok<EntryDto>, NotFound>> ReopenEntry(string code, long id, ReferenceDbContext db, CancellationToken ct)
    {
        var entry = await FindEntryAsync(db, code, id, ct);
        if (entry is null)
        {
            return TypedResults.NotFound();
        }

        entry.Reopen(await SameCodeAsync(db, entry, ct));
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(EntryDto.From(entry));
    }

    // Design R4: open contracts that hold the entry through a characteristic on the dictionary.
    [NonTransactional]
    [WolverineGet("/api/dictionaries/{code}/entries/{id:long}/usage")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<Results<Ok<EntryUsageDto>, NotFound>> EntryUsage(
        string code, long id, ReferenceDbContext db, IMessageBus bus, CancellationToken ct)
    {
        var entry = await db.Entries.AsNoTracking().SingleOrDefaultAsync(e => e.Id == id && db.Dictionaries.Any(d => d.Id == e.DictionaryId && d.Code == code), ct);
        if (entry is null)
        {
            return TypedResults.NotFound();
        }

        var characteristics = await bus.InvokeAsync<DictionaryCharacteristics>(new GetDictionaryCharacteristics(code), ct);
        var keys = characteristics.Characteristics.Select(c => $"{c.Code}={entry.Code}").ToList();
        var contracts = keys.Count == 0 ? 0 : (await bus.InvokeAsync<ContractCount>(new CountContractsByCharacteristics(keys), ct)).Count;
        return TypedResults.Ok(new EntryUsageDto(contracts));
    }

    /// <summary>
    /// Design R4, «Загрузить из Excel»: the first sheet, a header row, then a row per entry: «Код», «Название», a column
    /// per field by its name, «Действует с». An entry in force with the code is updated, a new code is added; a bad row
    /// is skipped and reported, the others are saved.
    /// </summary>
    [WolverinePost("/api/dictionaries/{code}/import")]
    [Authorize(Policy = Policies.ReferenceWrite)]
    public static async Task<Results<Ok<EntryImportResult>, NotFound>> Import(
        string code, HttpRequest http, ReferenceDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var dictionary = await db.Dictionaries.SingleOrDefaultAsync(d => d.Code == code, ct);
        if (dictionary is null)
        {
            return TypedResults.NotFound();
        }

        var form = http.HasFormContentType ? await http.ReadFormAsync(ct) : throw new DomainException("Загрузите файл Excel (.xlsx).");
        var file = form.Files.Count == 1 ? form.Files[0] : throw new DomainException("Загрузите один файл Excel (.xlsx).");
        if (file.Length == 0 || file.Length > MaxImportBytes)
        {
            throw new DomainException($"Файл должен быть непустым и не больше {MaxImportBytes / 1024 / 1024} МБ.");
        }

        IReadOnlyList<IReadOnlyDictionary<string, string>> rows;
        try
        {
            await using var stream = file.OpenReadStream();
            rows = XlsxRows.Read(stream);
        }
        catch (InvalidDataException e)
        {
            throw new DomainException(e.Message);
        }

        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var entries = await db.Entries.Where(e => e.DictionaryId == dictionary.Id).ToListAsync(ct);
        var codes = await CodesAsync(dictionary, db, ct);
        var errors = new List<EntryImportError>();
        int added = 0, updated = 0;
        var order = entries.Select(e => e.SortOrder).DefaultIfEmpty(0).Max();
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var entryCode = row.GetValueOrDefault("Код")?.Trim();
            var name = row.GetValueOrDefault("Название")?.Trim();
            if (string.IsNullOrEmpty(entryCode) && string.IsNullOrEmpty(name))
            {
                continue;
            }

            try
            {
                var values = dictionary.Fields.ToDictionary(f => f.Key, f => row.GetValueOrDefault(f.Name));
                var attributes = DictionaryFields.Check(dictionary.Fields, values, c => codes.GetValueOrDefault(c) ?? new HashSet<string>());
                var from = row.GetValueOrDefault("Действует с") is { Length: > 0 } text ? XlsxRows.Date(text) : today;
                var existing = entries.FirstOrDefault(e => e.Code == entryCode && e.IsActiveOn(today));
                if (existing is null)
                {
                    order += 10;
                    var entry = DictionaryEntry.Create(dictionary, entryCode ?? "", name ?? "", order, from, null, null, entries);
                    entry.SetDetails(attributes, null);
                    db.Entries.Add(entry);
                    entries.Add(entry);
                    added++;
                }
                else
                {
                    existing.Rename(name ?? "", existing.SortOrder, existing.Value);
                    existing.SetDetails(attributes, existing.Synonyms);
                    updated++;
                }
            }
            catch (DomainValidationException e)
            {
                errors.Add(new EntryImportError(i + 2, string.Join(" ", e.Errors.SelectMany(x => x.Value))));
            }
            catch (Exception e) when (e is DomainException or FormatException)
            {
                errors.Add(new EntryImportError(i + 2, e.Message));
            }
        }

        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(new EntryImportResult(added, updated, errors));
    }

    [WolverinePost("/api/dictionaries/{code}/entries/{id:long}/close")]
    [Authorize(Policy = Policies.ReferenceWrite)]
    public static async Task<Results<Ok<EntryDto>, NotFound>> CloseEntry(
        string code, long id, CloseEntryRequest request, ReferenceDbContext db, CancellationToken ct)
    {
        var entry = await FindEntryAsync(db, code, id, ct);
        if (entry is null)
        {
            return TypedResults.NotFound();
        }

        entry.Close(request.ValidTo);
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(EntryDto.From(entry));
    }

    private static Task<List<DictionaryEntry>> SameCodeAsync(ReferenceDbContext db, DictionaryEntry entry, CancellationToken ct) =>
        db.Entries.Where(e => e.DictionaryId == entry.DictionaryId && e.Code == entry.Code).ToListAsync(ct);

    private static async Task SetFieldsAsync(ReferenceDictionary dictionary, IReadOnlyList<DictionaryFieldInput>? fields, ReferenceDbContext db, CancellationToken ct)
    {
        if (fields is null)
        {
            return;
        }

        var referred = fields.Where(f => f.Type == DictionaryFieldType.Dictionary && !string.IsNullOrWhiteSpace(f.DictionaryCode)).Select(f => f.DictionaryCode!.Trim()).Distinct().ToList();
        var known = await db.Dictionaries.Where(d => referred.Contains(d.Code)).Select(d => d.Code).ToListAsync(ct);
        if (referred.Except(known).FirstOrDefault() is { } missing)
        {
            throw new DomainValidationException("Поля справочника не сохранены.", new Dictionary<string, string[]> { ["fields"] = [$"Справочника «{missing}» нет."] });
        }

        dictionary.SetFields(fields);
    }

    // The codes in force today of the dictionaries the fields take their values from.
    private static async Task<Dictionary<string, IReadOnlySet<string>>> CodesAsync(ReferenceDictionary dictionary, ReferenceDbContext db, CancellationToken ct)
    {
        var referred = dictionary.Fields.Where(f => f.Type == DictionaryFieldType.Dictionary).Select(f => f.DictionaryCode!).Distinct().ToList();
        if (referred.Count == 0)
        {
            return [];
        }

        var rows = await db.Entries.AsNoTracking()
            .Join(db.Dictionaries.Where(d => referred.Contains(d.Code)), e => e.DictionaryId, d => d.Id, (e, d) => new { Dictionary = d.Code, e.Code, e.ValidTo })
            .Where(x => x.ValidTo == null)
            .ToListAsync(ct);
        return rows.GroupBy(r => r.Dictionary).ToDictionary(g => g.Key, g => (IReadOnlySet<string>)g.Select(r => r.Code).ToHashSet(StringComparer.Ordinal));
    }

    private static async Task<Dictionary<string, string>> CheckAttributesAsync(
        ReferenceDictionary dictionary, IReadOnlyDictionary<string, string?>? values, ReferenceDbContext db, CancellationToken ct)
    {
        var codes = await CodesAsync(dictionary, db, ct);
        return DictionaryFields.Check(dictionary.Fields, values, c => codes.GetValueOrDefault(c) ?? new HashSet<string>());
    }

    private static async Task<DictionaryUsageDto> UsageAsync(ReferenceDictionary dictionary, ReferenceDbContext db, IMessageBus bus, CancellationToken ct)
    {
        var entryCount = await db.Entries.CountAsync(e => e.DictionaryId == dictionary.Id, ct);
        var characteristics = await bus.InvokeAsync<DictionaryCharacteristics>(new GetDictionaryCharacteristics(dictionary.Code), ct);
        var lookups = await bus.InvokeAsync<DictionaryLookups>(new GetDictionaryLookups(dictionary.Code), ct);
        var canDelete = !dictionary.IsSystem && characteristics.Characteristics.Count == 0 && lookups.Products.Count == 0;
        return new DictionaryUsageDto(entryCount, characteristics.Characteristics, lookups.Products, canDelete);
    }

    private static async Task<Results<Ok<DictionaryDto>, NotFound>> SetArchived(string code, bool archived, ReferenceDbContext db, CancellationToken ct)
    {
        var dictionary = await db.Dictionaries.SingleOrDefaultAsync(d => d.Code == code, ct);
        if (dictionary is null)
        {
            return TypedResults.NotFound();
        }

        if (archived)
        {
            dictionary.Archive();
        }
        else
        {
            dictionary.Restore();
        }

        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(DictionaryDto.From(dictionary));
    }

    /// <summary>Entries by depth in the parent tree: roots first.</summary>
    private static IEnumerable<List<DictionaryEntry>> Levels(IReadOnlyList<DictionaryEntry> entries)
    {
        var placed = new HashSet<long>();
        var level = entries.Where(e => e.ParentId is null).ToList();
        while (level.Count > 0)
        {
            placed.UnionWith(level.Select(e => e.Id));
            yield return level;
            level = entries.Where(e => e.ParentId is { } parent && placed.Contains(parent) && !placed.Contains(e.Id)).ToList();
        }
    }

    private static Task<DictionaryEntry?> FindEntryAsync(ReferenceDbContext db, string code, long id, CancellationToken ct) =>
        (from e in db.Entries
         join d in db.Dictionaries on e.DictionaryId equals d.Id
         where d.Code == code && e.Id == id
         select e).SingleOrDefaultAsync(ct);
}
