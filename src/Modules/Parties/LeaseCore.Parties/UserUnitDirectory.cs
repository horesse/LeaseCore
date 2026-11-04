using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Persistence;
using LeaseCore.SharedKernel.Scoping;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;

namespace LeaseCore.Parties;

/// <summary>
/// ORG-5: the caller's unit comes from the database by <c>sub</c> and is cached; a partner's unit is the one of the party its account is linked to (ORG-8, design A3).
/// The paths of all units are cached the same way and dropped together when a move completes (ORG-11) or a unit is
/// added, so during a move the filters keep comparing with the paths the records still have.
/// </summary>
[SystemHandler("Resolves the caller's unit, which is what the visibility filter needs in the first place.")]
internal sealed class UserUnitDirectory(PartiesDbContext db, HybridCache cache) : IUserUnitDirectory
{
    /// <summary>ORG-11: every cached unit carries it, so a move in the tree drops them all.</summary>
    internal const string Tag = "parties:units";

    private static readonly HybridCacheEntryOptions CacheOptions = new() { Expiration = TimeSpan.FromMinutes(5) };

    private static readonly string[] Tags = [Tag];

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
            Tags,
            cancellationToken);

    public async Task<PartnerUnit?> FindPartnerAsync(string subject, CancellationToken cancellationToken) =>
        await cache.GetOrCreateAsync(
            PartnerKey(subject),
            async ct =>
            {
                var party = await (
                        from a in db.PartnerAccounts.AsNoTracking()
                        join p in db.Parties.IgnoreQueryFilters().AsNoTracking() on a.PartyId equals p.Id
                        where a.Subject == subject
                        select p)
                    .SingleOrDefaultAsync(ct);
                return party is not null && party.HasRole(PartyRoleKind.Partner)
                    ? new PartnerUnit(
                        party.Id, party.OwnerUnitId, party.OwnerUnitPath.ToString(), party.Roles.Contains(new PartyRole(PartyRoleKind.Partner, PartnerKind.Agent)))
                    : null;
            },
            CacheOptions,
            Tags,
            cancellationToken);

    public async Task<IReadOnlyDictionary<long, string>> UnitPathsAsync(CancellationToken cancellationToken) =>
        await cache.GetOrCreateAsync(
            "parties:unit-paths",
            async ct => await db.OrgUnits.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Path.ToString(), ct),
            CacheOptions,
            Tags,
            cancellationToken);

    public Task InvalidateAsync(string subject, CancellationToken cancellationToken) =>
        cache.RemoveAsync([Key(subject), PartnerKey(subject)], cancellationToken).AsTask();

    private static string Key(string subject) => $"parties:user-unit:{subject}";

    private static string PartnerKey(string subject) => $"parties:partner-unit:{subject}";
}
