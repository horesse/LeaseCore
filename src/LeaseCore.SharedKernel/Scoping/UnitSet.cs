namespace LeaseCore.SharedKernel.Scoping;

/// <summary>
/// A unit that counts alone, without the units below it (an assignment to the unit only, design A8): a record is in it
/// when its unit is exactly <paramref name="Path"/>. <paramref name="Children"/> are the paths of the units right below
/// it, which a filter on ancestors (the audience of a document) has to leave out.
/// </summary>
public sealed record ExactUnit(string Path, IReadOnlyList<string> Children);

/// <summary>
/// Org units by ltree path, as filters compare them: whole subtrees by their <paramref name="Roots"/> and units without
/// their subtrees (<paramref name="Exact"/>). A record of a root or below one, or of an exact unit, is in the set.
/// </summary>
public sealed record UnitSet(IReadOnlyList<string> Roots, IReadOnlyList<ExactUnit> Exact)
{
    public static readonly UnitSet Empty = new([], []);

    public bool IsEmpty => Roots.Count == 0 && Exact.Count == 0;

    /// <summary>A record of <paramref name="path"/> is in the set.</summary>
    public bool Contains(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return Roots.Any(root => IsWithin(path, root)) || Exact.Any(e => e.Path == path);
    }

    /// <summary>
    /// The set of the units <paramref name="held"/> (paths), as compact as filters want it: a unit whose every unit below
    /// is held too is a root, other units count alone. <paramref name="tree"/> is every path of the company. A pure function.
    /// </summary>
    public static UnitSet Cover(IEnumerable<string> held, IReadOnlyCollection<string> tree)
    {
        ArgumentNullException.ThrowIfNull(held);
        ArgumentNullException.ThrowIfNull(tree);
        var set = held.ToHashSet(StringComparer.Ordinal);
        var roots = new List<string>();
        var exact = new List<ExactUnit>();
        foreach (var path in set.OrderBy(Depth).ThenBy(p => p, StringComparer.Ordinal))
        {
            if (roots.Any(root => IsWithin(path, root)))
            {
                continue;
            }

            var below = tree.Where(p => p != path && IsWithin(p, path)).ToList();
            if (below.All(set.Contains))
            {
                roots.Add(path);
            }
            else
            {
                exact.Add(new ExactUnit(path, below.Where(p => Depth(p) == Depth(path) + 1).Order(StringComparer.Ordinal).ToArray()));
            }
        }

        return new UnitSet(roots.Order(StringComparer.Ordinal).ToArray(), exact.OrderBy(e => e.Path, StringComparer.Ordinal).ToArray());
    }

    /// <summary><paramref name="path"/> is <paramref name="root"/> or below it (<c>1.2</c> and <c>1.2.*</c>, never <c>1.23</c>).</summary>
    public static bool IsWithin(string path, string root)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(root);
        return path == root || path.StartsWith(root + ".", StringComparison.Ordinal);
    }

    private static int Depth(string path) => path.Count(c => c == '.');
}
