using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Parties.Persistence;
using LeaseCore.SharedKernel.Scoping;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;

namespace LeaseCore.Parties;

/// <summary>ORG-5: the caller's unit comes from the database by <c>sub</c> and is cached.</summary>
[SystemHandler("Resolves the caller's unit, which is what the visibility filter needs in the first place.")]
internal sealed class UserUnitDirectory(PartiesDbContext db, HybridCache cache) : IUserUnitDirectory
{
    private static readonly HybridCacheEntryOptions CacheOptions = new() { Expiration = TimeSpan.FromMinutes(5) };

    public async Task<UserUnit?> FindAsync(string subject, CancellationToken cancellationToken) =>
        await cache.GetOrCreateAsync(
            Key(subject),
            async ct =>
            {
                var employee = await db.Employees.IgnoreQueryFilters()
                    .Where(e => e.AccountSubject == subject && e.DismissedOn == null)
                    .Select(e => new { e.UnitId, e.OwnerUnitPath })
                    .SingleOrDefaultAsync(ct);

                return employee is null ? null : new UserUnit(employee.UnitId, employee.OwnerUnitPath.ToString());
            },
            CacheOptions,
            cancellationToken: cancellationToken);

    public Task InvalidateAsync(string subject, CancellationToken cancellationToken) =>
        cache.RemoveAsync(Key(subject), cancellationToken).AsTask();

    private static string Key(string subject) => $"parties:user-unit:{subject}";
}
