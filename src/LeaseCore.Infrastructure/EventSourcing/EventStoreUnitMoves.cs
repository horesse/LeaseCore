using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Infrastructure.Tenancy;
using Marten;
using Microsoft.Extensions.DependencyInjection;

namespace LeaseCore.Infrastructure.EventSourcing;

public static class EventStoreUnitMoves
{
    /// <summary>
    /// ORG-11 for a module's event store: when a unit moves, every stream whose document (<typeparamref name="TDocument"/>,
    /// the inline snapshot) is owned by the unit or below gets the event <paramref name="moved"/> builds from the document
    /// and its new path. The document follows the event, so the move is part of each stream's history rather than a
    /// silent rewrite, and a projection rebuilt later lands on the same path.
    /// </summary>
    public static MartenServiceCollectionExtensions.MartenStoreExpression<TStore> FollowUnitMoves<TStore, TDocument>(
        this MartenServiceCollectionExtensions.MartenStoreExpression<TStore> expression, Func<TDocument, string> streamKey, Func<TDocument, string, object> moved)
        where TStore : class, IDocumentStore
        where TDocument : class, IVisibleDocument
    {
        ArgumentNullException.ThrowIfNull(expression);
        expression.Services.AddSingleton<IModuleDatabase>(services =>
            new EventStoreUnitMover<TStore, TDocument>(services.GetRequiredService<TStore>(), services.GetRequiredService<CurrentTenant>(), streamKey, moved));
        return expression;
    }
}

/// <summary>ORG-11 for documents that are not event streams (a saga): each one is rewritten in place.</summary>
public static class DocumentUnitMoves
{
    /// <summary>Moves every <typeparamref name="TDocument"/> of a moved unit: <paramref name="move"/> sets its new path and audience.</summary>
    public static MartenServiceCollectionExtensions.MartenStoreExpression<TStore> FollowUnitMoves<TStore, TDocument>(
        this MartenServiceCollectionExtensions.MartenStoreExpression<TStore> expression, Action<TDocument, string> move)
        where TStore : class, IDocumentStore
        where TDocument : class, IVisibleDocument
    {
        ArgumentNullException.ThrowIfNull(expression);
        expression.Services.AddSingleton<IModuleDatabase>(services => new DocumentUnitMover<TStore, TDocument>(services.GetRequiredService<TStore>(), services.GetRequiredService<CurrentTenant>(), move));
        return expression;
    }
}

internal sealed class DocumentUnitMover<TStore, TDocument>(TStore store, CurrentTenant tenant, Action<TDocument, string> move) : IModuleDatabase
    where TStore : IDocumentStore
    where TDocument : class, IVisibleDocument
{
    public string Name => typeof(TStore).Name;

    public Task<IReadOnlyList<string>> MigrateAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>([]);

    public async Task<int> MoveUnitAsync(string from, string to, CancellationToken cancellationToken)
    {
        await using var session = store.LightweightSession(tenant.Required.Id);
        var documents = await session.Query<TDocument>().ListedFor(DocumentVisibility.UnitKey(from)).ToListAsync(cancellationToken);
        foreach (var document in documents)
        {
            move(document, UnitPaths.Rebase(document.OwnerUnitPath, from, to));
            if (document is JasperFx.IRevisioned revisioned)
            {
                // A saga checks its revision on every write; the move is one more.
                session.UpdateRevision(document, revisioned.Version + 1);
            }
            else
            {
                session.Store(document);
            }
        }

        await session.SaveChangesAsync(cancellationToken);
        return documents.Count;
    }
}

internal sealed class EventStoreUnitMover<TStore, TDocument>(TStore store, CurrentTenant tenant, Func<TDocument, string> streamKey, Func<TDocument, string, object> moved) : IModuleDatabase
    where TStore : IDocumentStore
    where TDocument : class, IVisibleDocument
{
    public string Name => typeof(TStore).Name;

    /// <summary>Marten creates and updates its schema objects itself at start (<c>ApplyAllDatabaseChangesOnStartup</c>).</summary>
    public Task<IReadOnlyList<string>> MigrateAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>([]);

    public async Task<int> MoveUnitAsync(string from, string to, CancellationToken cancellationToken)
    {
        // Every document of the unit and below lists the unit itself in its audience.
        await using var session = store.LightweightSession(tenant.Required.Id);
        var documents = await session.Query<TDocument>().ListedFor(DocumentVisibility.UnitKey(from)).ToListAsync(cancellationToken);
        foreach (var document in documents)
        {
            session.Events.Append(streamKey(document), moved(document, UnitPaths.Rebase(document.OwnerUnitPath, from, to)));
        }

        await session.SaveChangesAsync(cancellationToken);
        return documents.Count;
    }
}
