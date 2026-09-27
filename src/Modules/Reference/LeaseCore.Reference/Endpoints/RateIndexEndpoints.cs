using LeaseCore.Reference.Contracts;
using LeaseCore.Reference.Domain;
using LeaseCore.Reference.Persistence;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Wolverine.EntityFrameworkCore;

namespace LeaseCore.Reference.Endpoints;

/// <param name="Current">The latest value on or before today; <c>null</c> when none is set yet.</param>
public sealed record RateIndexDto(long Id, string Code, string Name, decimal? Current, DateOnly? CurrentFrom);

public sealed record CreateRateIndexRequest(string Code, string Name);

public sealed record RateIndexValueDto(DateOnly Date, decimal Value);

public sealed record SetRateIndexValueRequest(DateOnly Date, decimal Value);

/// <summary>
/// REF-4: indexes for floating rates and their values by date. A new value is announced through the outbox, so
/// floating-rate contracts rebuild their schedule from that date (SCH-6).
/// </summary>
internal static class RateIndexEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/rate-indexes").WithTags("Rate indexes");

        group.MapGet("/", async (ReferenceDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
                return await db.RateIndexes.AsNoTracking()
                    .OrderBy(i => i.Name)
                    .Select(i => new
                    {
                        i.Id,
                        i.Code,
                        i.Name,
                        Last = db.RateIndexValues.Where(v => v.IndexId == i.Id && v.Date <= today).OrderByDescending(v => v.Date).FirstOrDefault(),
                    })
                    .Select(i => new RateIndexDto(i.Id, i.Code, i.Name, i.Last == null ? null : i.Last.Value, i.Last == null ? null : i.Last.Date))
                    .ToListAsync(ct);
            })
            .RequireAuthorization(Policies.Staff);

        group.MapPost("/", async (CreateRateIndexRequest request, ReferenceDbContext db, CancellationToken ct) =>
            {
                var index = RateIndex.Create(request.Code, request.Name);
                if (await db.RateIndexes.AnyAsync(i => i.Code == index.Code, ct))
                {
                    throw new ConflictException($"Индекс с кодом «{index.Code}» уже есть.");
                }

                db.RateIndexes.Add(index);
                await db.SaveChangesAsync(ct);
                return TypedResults.Created($"/api/rate-indexes/{index.Code}", new RateIndexDto(index.Id, index.Code, index.Name, null, null));
            })
            .RequireAuthorization(Policies.ReferenceAdmin);

        group.MapGet("/{code}/values", async (string code, ReferenceDbContext db, CancellationToken ct) =>
            {
                var index = await FindAsync(db, code, ct);
                return await db.RateIndexValues.AsNoTracking()
                    .Where(v => v.IndexId == index.Id)
                    .OrderByDescending(v => v.Date)
                    .Select(v => new RateIndexValueDto(v.Date, v.Value))
                    .ToListAsync(ct);
            })
            .RequireAuthorization(Policies.Staff);

        group.MapPut("/{code}/values", async (string code, SetRateIndexValueRequest request, IDbContextOutbox<ReferenceDbContext> outbox, CancellationToken ct) =>
            {
                var db = outbox.DbContext;
                var index = await FindAsync(db, code, ct);
                var row = await db.RateIndexValues.SingleOrDefaultAsync(v => v.IndexId == index.Id && v.Date == request.Date, ct);
                if (row is null)
                {
                    row = RateIndexValue.Create(index.Id, request.Date, request.Value);
                    db.RateIndexValues.Add(row);
                }
                else
                {
                    row.Set(request.Value);
                }

                await outbox.PublishAsync(new RateIndexValueSet(index.Code, row.Date, row.Value));
                await outbox.SaveChangesAndFlushMessagesAsync(ct);
                return new RateIndexValueDto(row.Date, row.Value);
            })
            .RequireAuthorization(Policies.ReferenceAdmin);
    }

    private static async Task<RateIndex> FindAsync(ReferenceDbContext db, string code, CancellationToken ct)
    {
        var normalized = code.Trim().ToLowerInvariant();
        return await db.RateIndexes.SingleOrDefaultAsync(i => i.Code == normalized, ct)
               ?? throw new NotFoundException($"Индекса «{code}» нет.");
    }
}
