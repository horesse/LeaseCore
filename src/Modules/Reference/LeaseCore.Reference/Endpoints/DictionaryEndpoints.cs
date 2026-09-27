using FluentValidation;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Infrastructure.Web;
using LeaseCore.Products.Contracts;
using LeaseCore.Reference.Domain;
using LeaseCore.Reference.Persistence;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Wolverine;

namespace LeaseCore.Reference.Endpoints;

public sealed record DictionaryDto(long Id, string Code, string Name, string? Description, bool IsSystem, bool IsHierarchical, bool IsArchived)
{
    internal static DictionaryDto From(ReferenceDictionary d) => new(d.Id, d.Code, d.Name, d.Description, d.IsSystem, d.IsHierarchical, d.IsArchived);
}

/// <param name="Characteristics">Characteristics that take their values from the dictionary, archived ones included.</param>
/// <param name="Products">Products whose formulas read the dictionary with <c>lookup()</c> (FRM-10).</param>
/// <param name="CanDelete">A user dictionary nothing refers to.</param>
public sealed record DictionaryUsageDto(
    int EntryCount, IReadOnlyList<DictionaryCharacteristicUse> Characteristics, IReadOnlyList<DictionaryLookupUse> Products, bool CanDelete);

/// <param name="Value">FRM-10: the row's coefficient for <c>lookup()</c>, if any.</param>
public sealed record EntryDto(long Id, string Code, string Name, int SortOrder, long? ParentId, DateOnly ValidFrom, DateOnly? ValidTo, decimal? Value)
{
    internal static EntryDto From(DictionaryEntry e) => new(e.Id, e.Code, e.Name, e.SortOrder, e.ParentId, e.ValidFrom, e.ValidTo, e.Value);
}

public sealed record CreateDictionaryRequest(string Code, string Name, bool IsHierarchical);

public sealed record UpdateDictionaryRequest(string Name, string? Description);

public sealed record CreateEntryRequest(string Code, string Name, int SortOrder, DateOnly ValidFrom, DateOnly? ValidTo, long? ParentId, decimal? Value = null);

public sealed record UpdateEntryRequest(string Name, int SortOrder, decimal? Value = null);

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
internal static class DictionaryEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/dictionaries").WithTags("Reference data");

        group.MapGet("/", async (ReferenceDbContext db, CancellationToken ct) =>
                (await db.Dictionaries.AsNoTracking().OrderBy(d => d.Name).ToListAsync(ct)).Select(DictionaryDto.From))
            .RequireAuthorization(Policies.Workspace);

        group.MapPost("/", async (CreateDictionaryRequest request, ReferenceDbContext db, CancellationToken ct) =>
            {
                var dictionary = ReferenceDictionary.Create(request.Code, request.Name, request.IsHierarchical);
                if (await db.Dictionaries.AnyAsync(d => d.Code == dictionary.Code, ct))
                {
                    throw new ConflictException($"Справочник с кодом «{dictionary.Code}» уже есть.");
                }

                db.Dictionaries.Add(dictionary);
                await db.SaveChangesAsync(ct);
                return TypedResults.Created($"/api/dictionaries/{dictionary.Code}", DictionaryDto.From(dictionary));
            })
            .Validate<CreateDictionaryRequest>()
            .RequireAuthorization(Policies.ReferenceAdmin);

        group.MapGet("/{code}", async Task<Results<Ok<DictionaryDto>, NotFound>> (string code, ReferenceDbContext db, CancellationToken ct) =>
                await db.Dictionaries.AsNoTracking().SingleOrDefaultAsync(d => d.Code == code, ct) is { } dictionary
                    ? TypedResults.Ok(DictionaryDto.From(dictionary))
                    : TypedResults.NotFound())
            .RequireAuthorization(Policies.Workspace);

        // The code is what characteristics and formulas refer to, so only the name and the description change.
        group.MapPut("/{code}", async Task<Results<Ok<DictionaryDto>, NotFound>> (
                string code, UpdateDictionaryRequest request, ReferenceDbContext db, CancellationToken ct) =>
            {
                var dictionary = await db.Dictionaries.SingleOrDefaultAsync(d => d.Code == code, ct);
                if (dictionary is null)
                {
                    return TypedResults.NotFound();
                }

                dictionary.Rename(request.Name, request.Description);
                await db.SaveChangesAsync(ct);
                return TypedResults.Ok(DictionaryDto.From(dictionary));
            })
            .Validate<UpdateDictionaryRequest>()
            .RequireAuthorization(Policies.ReferenceAdmin);

        group.MapGet("/{code}/usage", async Task<Results<Ok<DictionaryUsageDto>, NotFound>> (
                string code, ReferenceDbContext db, IMessageBus bus, CancellationToken ct) =>
            {
                var dictionary = await db.Dictionaries.AsNoTracking().SingleOrDefaultAsync(d => d.Code == code, ct);
                return dictionary is null ? TypedResults.NotFound() : TypedResults.Ok(await UsageAsync(dictionary, db, bus, ct));
            })
            .RequireAuthorization(Policies.Workspace);

        // A used dictionary is withdrawn from new characteristics instead of being deleted, like a characteristic (CHR-5).
        group.MapPost("/{code}/archive", (string code, ReferenceDbContext db, CancellationToken ct) => SetArchived(code, true, db, ct))
            .RequireAuthorization(Policies.ReferenceAdmin);

        group.MapPost("/{code}/restore", (string code, ReferenceDbContext db, CancellationToken ct) => SetArchived(code, false, db, ct))
            .RequireAuthorization(Policies.ReferenceAdmin);

        // Only while nothing refers to the code: characteristics (and through them documents) and lookup() in formulas.
        group.MapDelete("/{code}", async Task<Results<NoContent, NotFound>> (string code, ReferenceDbContext db, IMessageBus bus, CancellationToken ct) =>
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

                // Children first: an entry's parent is an entry of the same dictionary.
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                var entries = await db.Entries.Where(e => e.DictionaryId == dictionary.Id).ToListAsync(ct);
                foreach (var level in Levels(entries).Reverse())
                {
                    db.Entries.RemoveRange(level);
                    await db.SaveChangesAsync(ct);
                }

                db.Dictionaries.Remove(dictionary);
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
                return TypedResults.NoContent();
            })
            .RequireAuthorization(Policies.ReferenceAdmin);

        // Entries valid on a date (default: all periods). The date filter is what forms and validation (CHR-4) use.
        group.MapGet("/{code}/entries", async Task<Results<Ok<List<EntryDto>>, NotFound>> (
                string code, DateOnly? onDate, ReferenceDbContext db, CancellationToken ct) =>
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
            })
            .RequireAuthorization(Policies.Workspace);

        group.MapPost("/{code}/entries", async Task<Results<Created<EntryDto>, NotFound>> (
                string code, CreateEntryRequest request, ReferenceDbContext db, CancellationToken ct) =>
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
                db.Entries.Add(entry);
                await db.SaveChangesAsync(ct);
                return TypedResults.Created($"/api/dictionaries/{code}/entries/{entry.Id}", EntryDto.From(entry));
            })
            .Validate<CreateEntryRequest>()
            .RequireAuthorization(Policies.ReferenceAdmin);

        group.MapPut("/{code}/entries/{id:long}", async Task<Results<Ok<EntryDto>, NotFound>> (
                string code, long id, UpdateEntryRequest request, ReferenceDbContext db, CancellationToken ct) =>
            {
                var entry = await FindEntryAsync(db, code, id, ct);
                if (entry is null)
                {
                    return TypedResults.NotFound();
                }

                entry.Rename(request.Name, request.SortOrder, request.Value);
                await db.SaveChangesAsync(ct);
                return TypedResults.Ok(EntryDto.From(entry));
            })
            .RequireAuthorization(Policies.ReferenceAdmin);

        group.MapPost("/{code}/entries/{id:long}/close", async Task<Results<Ok<EntryDto>, NotFound>> (
                string code, long id, CloseEntryRequest request, ReferenceDbContext db, CancellationToken ct) =>
            {
                var entry = await FindEntryAsync(db, code, id, ct);
                if (entry is null)
                {
                    return TypedResults.NotFound();
                }

                entry.Close(request.ValidTo);
                await db.SaveChangesAsync(ct);
                return TypedResults.Ok(EntryDto.From(entry));
            })
            .RequireAuthorization(Policies.ReferenceAdmin);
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
