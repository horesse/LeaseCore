using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Scoping;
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
            new EventStoreUnitMover<TStore, TDocument>(services.GetRequiredService<TStore>(), streamKey, moved));
        return expression;
    }
}

internal sealed class EventStoreUnitMover<TStore, TDocument>(TStore store, Func<TDocument, string> streamKey, Func<TDocument, string, object> moved) : IModuleDatabase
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
        await using var session = store.LightweightSession();
        var documents = await session.Query<TDocument>().ListedFor(DocumentVisibility.UnitKey(from)).ToListAsync(cancellationToken);
        foreach (var document in documents)
        {
            session.Events.Append(streamKey(document), moved(document, UnitPaths.Rebase(document.OwnerUnitPath, from, to)));
        }

        await session.SaveChangesAsync(cancellationToken);
        return documents.Count;
    }
}
