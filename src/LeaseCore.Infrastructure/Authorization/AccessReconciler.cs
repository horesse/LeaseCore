using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LeaseCore.Infrastructure.Authorization;

/// <summary>
/// A module that keeps tuples in OpenFGA: the facts are its data, the tuples follow them (docs/authorization.md). Each
/// source owns some relations outright, and reconciling makes the tuples of those relations exactly what it wants.
/// </summary>
public interface IAccessTupleSource
{
    string Name { get; }

    /// <summary>Relations only this source writes, as (object type, relation): <c>("org_unit", "member")</c>.</summary>
    IReadOnlyCollection<(string Type, string Relation)> Owns { get; }

    /// <summary>Every tuple the data says there should be, of the relations in <see cref="Owns"/>.</summary>
    Task<IReadOnlyCollection<AccessTuple>> DesiredAsync(IServiceProvider services, CancellationToken cancellationToken);
}

/// <summary>
/// Makes OpenFGA hold exactly the tuples the sources want: at start, before the API serves (so a new or emptied store is
/// filled), and as a background job that repairs whatever a lost message left behind. The changes of a single record go
/// through the module's own messages; this is the safety net, and it is idempotent.
/// </summary>
public sealed partial class AccessReconciler(
    AccessStore store,
    IEnumerable<IAccessTupleSource> sources,
    AccessResolver resolver,
    IServiceScopeFactory scopes,
    ILogger<AccessReconciler> logger)
{
    /// <summary>Returns how many tuples were written or deleted.</summary>
    public async Task<int> ReconcileAsync(CancellationToken ct)
    {
        await store.EnsureReadyAsync(ct);
        var stored = await store.ReadAsync(null, null, null, ct);
        var changed = 0;
        await using var scope = scopes.CreateAsyncScope();
        foreach (var source in sources)
        {
            var owns = source.Owns.ToHashSet();
            var desired = await source.DesiredAsync(scope.ServiceProvider, ct);
            if (desired.FirstOrDefault(t => !owns.Contains((TypeOf(t.Object), t.Relation))) is { } stranger)
            {
                throw new InvalidOperationException($"{source.Name} wants a tuple of a relation it does not own: {stranger}");
            }

            var changes = AccessChanges.Between(stored.Where(t => owns.Contains((TypeOf(t.Object), t.Relation))), desired);
            if (changes.IsEmpty)
            {
                continue;
            }

            await store.ApplyAsync(changes, ct);
            Reconciled(logger, source.Name, changes.Writes.Count, changes.Deletes.Count);
            changed += changes.Writes.Count + changes.Deletes.Count;
        }

        if (changed > 0)
        {
            await resolver.InvalidateAllAsync(ct);
        }

        return changed;
    }

    private static string TypeOf(string @object) => @object[..@object.IndexOf(':', StringComparison.Ordinal)];

    [LoggerMessage(Level = LogLevel.Information, Message = "OpenFGA tuples of {Source} reconciled: {Written} written, {Deleted} deleted")]
    private static partial void Reconciled(ILogger logger, string source, int written, int deleted);
}

/// <summary>The realm roles of Keycloak and the company relations they mean (<see cref="AccessModel.RoleWiring"/>).</summary>
internal sealed class RoleWiringSource : IAccessTupleSource
{
    public string Name => "roles";

    public IReadOnlyCollection<(string Type, string Relation)> Owns { get; } =
        AccessModel.RoleRelations.Values.Select(r => ("company", r)).ToArray();

    public Task<IReadOnlyCollection<AccessTuple>> DesiredAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyCollection<AccessTuple>>([.. AccessModel.RoleWiring()]);
}
