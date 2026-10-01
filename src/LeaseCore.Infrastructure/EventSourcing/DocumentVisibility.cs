using System.Globalization;
using System.Linq.Expressions;
using LeaseCore.Infrastructure.Scoping;

namespace LeaseCore.Infrastructure.EventSourcing;

/// <summary>
/// A Marten document owned by an org unit (ORG-3) and seen by the partners taking part in it (ORG-8): the analogue of
/// <see cref="IPartnerVisible"/> for documents. Marten has no global query filters, so visibility is data: every
/// document lists the keys of whoever may see it (<see cref="DocumentVisibility.Keys"/>), the owner unit and each of
/// its ancestors, and each partner, and a query keeps the documents that list the caller's key
/// (<see cref="DocumentVisibility.VisibleTo{T}"/>). An exact match on an array, unlike <c>LIKE</c> on a path, has no
/// wildcard to escape and is served by a GIN index.
/// </summary>
public interface IVisibleDocument
{
    /// <summary>ltree path of the owning unit, e.g. <c>hq.minsk.minsk1</c>.</summary>
    string OwnerUnitPath { get; }

    /// <summary>Who sees the document: <c>unit:hq</c>, <c>unit:hq.minsk</c>, …, <c>partner:17</c>.</summary>
    string[] Audience { get; }
}

public static class DocumentVisibility
{
    /// <summary>The audience of a document owned by <paramref name="ownerUnitPath"/> with these partners.</summary>
    public static string[] Keys(string ownerUnitPath, IEnumerable<long> partnerIds)
    {
        ArgumentNullException.ThrowIfNull(ownerUnitPath);
        ArgumentNullException.ThrowIfNull(partnerIds);
        var labels = ownerUnitPath.Split('.');
        return Enumerable.Range(1, labels.Length)
            .Select(n => UnitKey(string.Join('.', labels.Take(n))))
            .Concat(partnerIds.Distinct().Order().Select(PartnerKey))
            .ToArray();
    }

    /// <summary>The caller's key: their unit's path, or the partner they are (ORG-8). A caller without a unit has a key no document lists.</summary>
    public static string ViewerKey(this UnitScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return scope.PartnerId is { } partner ? PartnerKey(partner) : UnitKey(scope.Path.ToString());
    }

    /// <summary>ORG-4, ORG-5, ORG-8 for one document already loaded: a command checks it before it changes anything.</summary>
    public static bool Sees(this UnitScope scope, IVisibleDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return document.Audience.Contains(scope.ViewerKey(), StringComparer.Ordinal);
    }

    /// <summary>ORG-4, ORG-5, ORG-8: only the documents the caller sees.</summary>
    public static IQueryable<T> VisibleTo<T>(this IQueryable<T> query, UnitScope scope)
        where T : IVisibleDocument
    {
        ArgumentNullException.ThrowIfNull(query);
        return query.ListedFor(scope.ViewerKey());
    }

    /// <summary>The documents whose audience lists <paramref name="key"/>.</summary>
    public static IQueryable<T> ListedFor<T>(this IQueryable<T> query, string key)
        where T : IVisibleDocument
    {
        ArgumentNullException.ThrowIfNull(query);

        // Built on the concrete type's property, so Marten maps it like any member of the document.
        var document = Expression.Parameter(typeof(T), "d");
        var audience = Expression.Property(document, typeof(T).GetProperty(nameof(IVisibleDocument.Audience))!);
        var contains = Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [typeof(string)], audience, Expression.Constant(key));
        return query.Where(Expression.Lambda<Func<T, bool>>(contains, document));
    }

    /// <summary>The key of a unit: every document owned by it or below lists it.</summary>
    public static string UnitKey(string path) => $"unit:{path}";

    private static string PartnerKey(long partnerId) => $"partner:{partnerId.ToString(CultureInfo.InvariantCulture)}";
}
