namespace LeaseCore.Infrastructure.Authorization;

/// <summary>
/// A relationship tuple of OpenFGA: <paramref name="User"/> is <paramref name="Relation"/> of <paramref name="Object"/>,
/// e.g. <c>user:…  member  org_unit:3</c>. <paramref name="ExpiresAt"/> puts the condition of a grant that ends on it
/// (<see cref="AccessModel.GrantCondition"/>); the model has no other condition.
/// </summary>
public sealed record AccessTuple(string User, string Relation, string Object, DateTimeOffset? ExpiresAt = null)
{
    /// <summary>What OpenFGA keys a tuple by: one tuple per user, relation and object, whatever its condition.</summary>
    public (string User, string Relation, string Object) Key => (User, Relation, Object);

    public override string ToString() => ExpiresAt is { } at ? $"{User} {Relation} {Object} until {at:O}" : $"{User} {Relation} {Object}";
}

/// <summary>What has to change in OpenFGA so that the tuples it holds become the ones the data says.</summary>
public sealed record AccessChanges(IReadOnlyList<AccessTuple> Deletes, IReadOnlyList<AccessTuple> Writes)
{
    public bool IsEmpty => Deletes.Count == 0 && Writes.Count == 0;

    /// <summary>
    /// <paramref name="current"/> → <paramref name="desired"/>: what is missing is written, what is extra is deleted, and a
    /// tuple whose expiry moved is deleted and written again (OpenFGA keeps one tuple per key). A pure function.
    /// </summary>
    public static AccessChanges Between(IEnumerable<AccessTuple> current, IEnumerable<AccessTuple> desired)
    {
        var have = current.DistinctBy(t => t.Key).ToDictionary(t => t.Key);
        var want = desired.DistinctBy(t => t.Key).ToDictionary(t => t.Key);
        var deletes = have.Values.Where(t => !want.TryGetValue(t.Key, out var w) || !SameExpiry(t, w)).ToList();
        var writes = want.Values.Where(t => !have.TryGetValue(t.Key, out var h) || !SameExpiry(h, t)).ToList();
        return new AccessChanges(deletes, writes);
    }

    // OpenFGA keeps a timestamp to the second.
    private static bool SameExpiry(AccessTuple a, AccessTuple b) =>
        a.ExpiresAt?.ToUnixTimeSeconds() == b.ExpiresAt?.ToUnixTimeSeconds();
}
