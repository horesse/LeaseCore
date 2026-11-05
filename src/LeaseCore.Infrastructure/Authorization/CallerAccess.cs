using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;

namespace LeaseCore.Infrastructure.Authorization;

/// <summary>
/// What OpenFGA said about the caller of this request: the relations of their account (the named policies they pass and
/// the permissions they hold anywhere) and the unit permissions they hold in the whole company. Filled once per request
/// by <see cref="CallerAccessMiddleware"/>, read by the policies (<see cref="AccessRequirement"/>), the actions of records,
/// the masking of sensitive data and <c>/api/me</c>.
/// </summary>
public sealed class CallerAccess
{
    private HashSet<string> _relations = new(StringComparer.Ordinal);

    private HashSet<string> _companyWide = new(StringComparer.Ordinal);

    public string? Subject { get; private set; }

    public bool IsResolved => Subject is not null;

    public IReadOnlyCollection<string> Relations => _relations;

    /// <summary>The permissions the caller holds in some unit or in the whole company, in catalog order.</summary>
    public IReadOnlyList<string> Permissions =>
        SharedKernel.Security.Permissions.All.Where(p => _relations.Contains(p.Relation)).Select(p => p.Code).ToArray();

    public bool Has(string relation) => _relations.Contains(relation);

    /// <summary>The caller holds <paramref name="permission"/> somewhere.</summary>
    public bool Holds(string permission) => _relations.Contains(AccessModel.RelationOf(permission));

    /// <summary>The caller holds the unit permission <paramref name="permission"/> in every unit of the company.</summary>
    public bool HoldsEverywhere(string permission) => _companyWide.Contains(AccessModel.RelationOf(permission));

    internal void Set(string subject, CallerRelations relations)
    {
        Subject = subject;
        _relations = new HashSet<string>(relations.Account, StringComparer.Ordinal);
        _companyWide = new HashSet<string>(relations.CompanyWide, StringComparer.Ordinal);
    }

    /// <summary>The caller's access; nothing outside a request or before the middleware ran.</summary>
    public static CallerAccess Of(HttpContext? http) => http?.RequestServices.GetService<CallerAccess>() ?? new CallerAccess();
}

/// <summary>
/// The answers of OpenFGA about one user, cached for a minute (HybridCache, so Redis shares them between API nodes). A
/// change of the user's tuples drops theirs (<see cref="InvalidateUserAsync"/>), a change of the tree or of a role drops
/// everybody's (<see cref="InvalidateTreeAsync"/>, <see cref="InvalidateAllAsync"/>); an assignment that starts or ends
/// is honoured within the minute.
/// </summary>
public sealed class AccessResolver(AccessStore store, HybridCache cache, TimeProvider clock)
{
    private const string Tag = "access";
    private const string TreeTag = "access:tree";

    private static readonly HybridCacheEntryOptions Options = new() { Expiration = TimeSpan.FromMinutes(1), LocalCacheExpiration = TimeSpan.FromMinutes(1) };

    /// <summary>What <paramref name="subject"/> holds with the realm roles of their token.</summary>
    public async Task<CallerRelations> RelationsAsync(string subject, IEnumerable<string> roles, CancellationToken ct)
    {
        var known = roles.Where(AccessModel.RoleRelations.ContainsKey).Distinct().Order(StringComparer.Ordinal).ToArray();
        return await cache.GetOrCreateAsync(
            $"access:relations:{subject}:{string.Join(',', known)}",
            (Subject: subject, Roles: known, Store: store, Now: clock.GetUtcNow()),
            static async (state, token) => await state.Store.CallerRelationsAsync(state.Subject, state.Roles, state.Now, token),
            Options,
            [Tag, UserTag(subject)],
            ct);
    }

    /// <summary>The ids of the org units where <paramref name="subject"/> holds the unit permission <paramref name="permission"/> now.</summary>
    public async Task<IReadOnlyList<long>> UnitsAsync(string subject, string permission, CancellationToken ct) =>
        await cache.GetOrCreateAsync(
            $"access:units:{subject}:{permission}",
            (Subject: subject, Relation: AccessModel.RelationOf(permission), Store: store, Now: clock.GetUtcNow()),
            static async (state, token) => (await state.Store.UnitsAsync(state.Subject, state.Relation, state.Now, token)).ToArray(),
            Options,
            [Tag, TreeTag, UserTag(subject)],
            ct);

    public Task InvalidateUserAsync(string subject, CancellationToken ct) => cache.RemoveByTagAsync(UserTag(subject), ct).AsTask();

    public Task InvalidateTreeAsync(CancellationToken ct) => cache.RemoveByTagAsync(TreeTag, ct).AsTask();

    public Task InvalidateAllAsync(CancellationToken ct) => cache.RemoveByTagAsync(Tag, ct).AsTask();

    private static string UserTag(string subject) => $"access:user:{subject}";
}

/// <summary>A named policy (<c>Policies</c>) as a relation of the caller's account in OpenFGA.</summary>
public sealed record AccessRequirement(string Relation) : IAuthorizationRequirement
{
    public override string ToString() => $"OpenFGA account#{Relation}";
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
