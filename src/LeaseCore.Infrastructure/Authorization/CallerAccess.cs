using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;

namespace LeaseCore.Infrastructure.Authorization;

/// <summary>
/// What OpenFGA said about the caller of this request: the company relations they have (roles that count, what the
/// named policies ask, <c>pii_reader</c>). Filled once per request by <see cref="CallerAccessMiddleware"/>, read by the
/// policies (<see cref="AccessRequirement"/>), the masking of sensitive data and <c>/api/me</c>.
/// </summary>
public sealed class CallerAccess
{
    private HashSet<string> _relations = new(StringComparer.Ordinal);

    public string? Subject { get; private set; }

    public bool IsResolved => Subject is not null;

    public IReadOnlyCollection<string> Relations => _relations;

    public bool Has(string relation) => _relations.Contains(relation);

    internal void Set(string subject, IEnumerable<string> relations)
    {
        Subject = subject;
        _relations = new HashSet<string>(relations, StringComparer.Ordinal);
    }

    /// <summary>The caller's access; nothing outside a request or before the middleware ran.</summary>
    public static CallerAccess Of(HttpContext? http) => http?.RequestServices.GetService<CallerAccess>() ?? new CallerAccess();
}

/// <summary>
/// The answers of OpenFGA about one user, cached for a minute (HybridCache, so Redis shares them between API nodes). A
/// change of the user's tuples drops theirs (<see cref="InvalidateUserAsync"/>), a change of the tree drops everybody's
/// units (<see cref="InvalidateTreeAsync"/>); a grant that ends is honoured within the minute.
/// </summary>
public sealed class AccessResolver(AccessStore store, HybridCache cache, TimeProvider clock)
{
    private const string Tag = "access";
    private const string TreeTag = "access:tree";

    private static readonly HybridCacheEntryOptions Options = new() { Expiration = TimeSpan.FromMinutes(1), LocalCacheExpiration = TimeSpan.FromMinutes(1) };

    /// <summary>Company relations of <paramref name="subject"/> with the realm roles of their token.</summary>
    public async Task<IReadOnlyList<string>> RelationsAsync(string subject, IEnumerable<string> roles, CancellationToken ct)
    {
        var known = roles.Where(AccessModel.RoleRelations.ContainsKey).Distinct().Order(StringComparer.Ordinal).ToArray();
        return await cache.GetOrCreateAsync(
            $"access:relations:{subject}:{string.Join(',', known)}",
            (Subject: subject, Roles: known, Store: store),
            static async (state, token) => (await state.Store.CompanyRelationsAsync(state.Subject, state.Roles, token)).ToArray(),
            Options,
            [Tag, UserTag(subject)],
            ct);
    }

    /// <summary>The ids of the org units <paramref name="subject"/> sees now (ORG-4, ORG-18).</summary>
    public async Task<IReadOnlyList<long>> UnitsAsync(string subject, CancellationToken ct) =>
        await cache.GetOrCreateAsync(
            $"access:units:{subject}",
            (Subject: subject, Store: store, Now: clock.GetUtcNow()),
            static async (state, token) => (await state.Store.VisibleUnitsAsync(state.Subject, state.Now, token)).ToArray(),
            Options,
            [Tag, TreeTag, UserTag(subject)],
            ct);

    /// <summary>ORG-19: the ids of the org units whose records <paramref name="subject"/> changes under a role held in units.</summary>
    public async Task<IReadOnlyList<long>> RoleUnitsAsync(string subject, AccessModel.UnitRole role, CancellationToken ct) =>
        await cache.GetOrCreateAsync(
            $"access:role-units:{subject}:{role.Key}",
            (Subject: subject, Relation: role.OnUnit, Store: store, Now: clock.GetUtcNow()),
            static async (state, token) => (await state.Store.UnitsAsync(state.Subject, state.Relation, state.Now, token)).ToArray(),
            Options,
            [Tag, TreeTag, UserTag(subject)],
            ct);

    public Task InvalidateUserAsync(string subject, CancellationToken ct) => cache.RemoveByTagAsync(UserTag(subject), ct).AsTask();

    public Task InvalidateTreeAsync(CancellationToken ct) => cache.RemoveByTagAsync(TreeTag, ct).AsTask();

    public Task InvalidateAllAsync(CancellationToken ct) => cache.RemoveByTagAsync(Tag, ct).AsTask();

    private static string UserTag(string subject) => $"access:user:{subject}";
}

/// <summary>A named policy (<c>Policies</c>) as a relation of the company in OpenFGA.</summary>
public sealed record AccessRequirement(string Relation) : IAuthorizationRequirement
{
    public override string ToString() => $"OpenFGA {AccessModel.Company}#{Relation}";
}

/// <summary>Passes when OpenFGA gave the caller the relation; the answer is already in <see cref="CallerAccess"/>.</summary>
internal sealed class AccessRequirementHandler : AuthorizationHandler<AccessRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, AccessRequirement requirement)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(requirement);
        if (context.Resource is HttpContext http && CallerAccess.Of(http).Has(requirement.Relation))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
