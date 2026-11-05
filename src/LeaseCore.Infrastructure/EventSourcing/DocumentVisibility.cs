using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.SharedKernel.Scoping;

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

    /// <summary>ORG-4, ORG-5, ORG-8 for one document already loaded: a command checks it before it changes anything.</summary>
    public static bool Sees(this UnitScope scope, IVisibleDocument document)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(document);
        return scope.PartnerId is { } partner
            ? document.Audience.Contains(PartnerKey(partner), StringComparer.Ordinal)
            : UnitsFor(scope, document.GetType()).Contains(document.OwnerUnitPath);
    }

    /// <summary>
    /// ORG-4, ORG-5, ORG-8: only the documents the caller sees: those of the units where they hold the type's reading
    /// permission (<see cref="VisibleWithAttribute"/>), or the ones a partner takes part in. A document lists every
    /// ancestor of its unit, so a root of a subtree is one key; a unit without its subtree is its key without the keys
    /// of the units right below it.
    /// </summary>
    public static IQueryable<T> VisibleTo<T>(this IQueryable<T> query, UnitScope scope)
        where T : IVisibleDocument
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(scope);
        if (scope.PartnerId is { } partner)
        {
            return query.ListedFor(PartnerKey(partner));
        }

        var units = UnitsFor(scope, typeof(T));
        if (units.IsEmpty)
        {
            return query.ListedFor(UnitKey(UnitScope.Nowhere.ToString()));
        }

        var document = Expression.Parameter(typeof(T), "d");
        var audience = Expression.Property(document, typeof(T).GetProperty(nameof(IVisibleDocument.Audience))!);
        Expression Listed(string key) => Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [typeof(string)], audience, Expression.Constant(key));
        var visible = units.Roots.Select(root => Listed(UnitKey(root)))
            .Concat(units.Exact.Select(e => e.Children.Aggregate(Listed(UnitKey(e.Path)), (all, child) => Expression.AndAlso(all, Expression.Not(Listed(UnitKey(child)))))))
            .Aggregate(Expression.OrElse);
        return query.Where(Expression.Lambda<Func<T, bool>>(visible, document));
    }

    private static UnitSet UnitsFor(UnitScope scope, Type documentType) =>
        documentType.GetCustomAttribute<VisibleWithAttribute>()?.ReadPermission is { } permission ? scope.UnitsOf(permission) : scope.Visible;

    /// <summary>The documents whose audience lists any of <paramref name="keys"/>: one containment per key, each served by the GIN index.</summary>
    public static IQueryable<T> ListedFor<T>(this IQueryable<T> query, IReadOnlyList<string> keys)
        where T : IVisibleDocument
    {
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(keys);
        if (keys.Count == 0)
        {
            throw new ArgumentException("At least one key.", nameof(keys));
        }

        // Built on the concrete type's property, so Marten maps it like any member of the document.
        var document = Expression.Parameter(typeof(T), "d");
        var audience = Expression.Property(document, typeof(T).GetProperty(nameof(IVisibleDocument.Audience))!);
        var listed = keys
            .Select(key => (Expression)Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [typeof(string)], audience, Expression.Constant(key)))
            .Aggregate(Expression.OrElse);
        return query.Where(Expression.Lambda<Func<T, bool>>(listed, document));
    }

    /// <summary>The documents whose audience lists <paramref name="key"/>.</summary>
    public static IQueryable<T> ListedFor<T>(this IQueryable<T> query, string key)
        where T : IVisibleDocument => query.ListedFor([key]);

    /// <summary>The key of a unit: every document owned by it or below lists it.</summary>
    public static string UnitKey(string path) => $"unit:{path}";

    private static string PartnerKey(long partnerId) => $"partner:{partnerId.ToString(CultureInfo.InvariantCulture)}";
}
