using LeaseCore.Contracts.Contracts;
using LeaseCore.Reference.Contracts;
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
using Wolverine.EntityFrameworkCore;
using Wolverine.Http;

namespace LeaseCore.Reference.Endpoints;

/// <param name="Current">The latest value on or before today; <c>null</c> when none is set yet.</param>
/// <param name="Previous">Design R2: the value before <paramref name="Current"/>, for the change on the card.</param>
/// <param name="Currency">The currency of the contracts that follow the index, when it has one.</param>
/// <param name="Contracts">Open contracts with an item at «index + margin» on it.</param>
public sealed record RateIndexDto(
    long Id, string Code, string Name, decimal? Current, DateOnly? CurrentFrom, decimal? Previous = null, string? Currency = null, int Contracts = 0);

/// <param name="FirstFrom">Design R2: the first value of the index is entered with it.</param>
public sealed record CreateRateIndexRequest(string Code, string Name, string? Currency = null, DateOnly? FirstFrom = null, decimal? FirstValue = null);

public sealed record RateIndexValueDto(DateOnly Date, decimal Value, string? Basis = null);

/// <param name="Basis">Design R2, «Основание»: the act the value comes from.</param>
public sealed record SetRateIndexValueRequest(DateOnly Date, decimal Value, string? Basis = null);

/// <summary>
/// REF-4: indexes for floating rates and their values by date. A new value is announced through the outbox, so
/// floating-rate contracts rebuild their schedule from that date (SCH-6).
/// </summary>
[Tags("Rate indexes")]
public static class RateIndexEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/rate-indexes")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<List<RateIndexDto>> List(ReferenceDbContext db, IMessageBus bus, TimeProvider clock, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        var rows = await db.RateIndexes.AsNoTracking()
            .OrderBy(i => i.Name)
            .Select(i => new
            {
                i.Id,
                i.Code,
                i.Name,
                i.Currency,
                Last = db.RateIndexValues.Where(v => v.IndexId == i.Id && v.Date <= today).OrderByDescending(v => v.Date).Take(2).ToList(),
            })
            .ToListAsync(ct);
        var contracts = rows.Count == 0
            ? new Dictionary<string, int>()
            : (await bus.InvokeAsync<RateIndexContracts>(new CountContractsByRateIndex([.. rows.Select(r => r.Code)]), ct)).Counts;
        return
        [
            .. rows.Select(i => new RateIndexDto(
                i.Id, i.Code, i.Name, i.Last.FirstOrDefault()?.Value, i.Last.FirstOrDefault()?.Date, i.Last.Skip(1).FirstOrDefault()?.Value, i.Currency,
                contracts.GetValueOrDefault(i.Code))),
        ];
    }

    [WolverinePost("/api/rate-indexes")]
    [Authorize(Policy = Policies.ReferenceWrite)]
    public static async Task<Created<RateIndexDto>> Create(
        CreateRateIndexRequest request, ReferenceDbContext db, CancellationToken ct)
    {
        var index = RateIndex.Create(request.Code, request.Name, request.Currency);
        if (await db.RateIndexes.AnyAsync(i => i.Code == index.Code, ct))
        {
            throw new ConflictException($"Индекс с кодом «{index.Code}» уже есть.");
        }

        db.RateIndexes.Add(index);
        await db.SaveChangesAsync(ct);
        RateIndexValue? first = null;
        if (request.FirstFrom is { } from && request.FirstValue is { } value)
        {
            // Nothing follows a new index yet, so the first value needs no announcement.
            first = RateIndexValue.Create(index.Id, from, value);
            db.RateIndexValues.Add(first);
            await db.SaveChangesAsync(ct);
        }

        return TypedResults.Created(
            $"/api/rate-indexes/{index.Code}", new RateIndexDto(index.Id, index.Code, index.Name, first?.Value, first?.Date, null, index.Currency));
    }

    [NonTransactional]
    [WolverineGet("/api/rate-indexes/{code}/values")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<List<RateIndexValueDto>> Values(string code, ReferenceDbContext db, CancellationToken ct)
    {
        var index = await FindAsync(db, code, ct);
        return await db.RateIndexValues.AsNoTracking()
            .Where(v => v.IndexId == index.Id)
            .OrderByDescending(v => v.Date)
            .Select(v => new RateIndexValueDto(v.Date, v.Value, v.Basis))
            .ToListAsync(ct);
    }

    [WolverinePut("/api/rate-indexes/{code}/values")]
    [Authorize(Policy = Policies.ReferenceWrite)]
    public static async Task<(RateIndexValueDto, RateIndexValueSet)> SetValue(
        string code, SetRateIndexValueRequest request, ReferenceDbContext db, CancellationToken ct)
    {
        var index = await FindAsync(db, code, ct);
        var row = await db.RateIndexValues.SingleOrDefaultAsync(v => v.IndexId == index.Id && v.Date == request.Date, ct);
        if (row is null)
        {
            row = RateIndexValue.Create(index.Id, request.Date, request.Value, request.Basis);
            db.RateIndexValues.Add(row);
        }
        else
        {
            row.Set(request.Value, request.Basis);
        }

        return (new RateIndexValueDto(row.Date, row.Value, row.Basis), new RateIndexValueSet(index.Code, row.Date, row.Value));
    }

    private static async Task<RateIndex> FindAsync(ReferenceDbContext db, string code, CancellationToken ct)
    {
        var normalized = code.Trim().ToLowerInvariant();
        return await db.RateIndexes.SingleOrDefaultAsync(i => i.Code == normalized, ct)
               ?? throw new NotFoundException($"Индекса «{code}» нет.");
    }
}
