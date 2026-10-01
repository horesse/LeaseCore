using LeaseCore.Contracts.Domain;

namespace LeaseCore.Contracts.Revisions;

/// <summary>
/// CTR-4, CTR-5: which signed revision is the contract on a date. A revision has two times: when it applies from
/// (<see cref="IRevisionDates.EffectiveFrom"/>, may be in the past) and when we learned of it (<see cref="IRevisionDates.SignedAt"/>).
/// «The contract on D» is the revision with the latest effective date not after D, the later-signed one on a tie;
/// «the contract on D as we knew it at K» looks only at the revisions signed before K. Pure: it works on the contract's
/// revision headers as on the revision documents.
/// </summary>
public static class RevisionTimeline
{
    /// <param name="knownBefore">Only revisions recorded before this moment; <c>null</c> for everything known now.</param>
    /// <returns><c>null</c> when no revision applies on <paramref name="on"/> yet.</returns>
    public static T? InForce<T>(IEnumerable<T> revisions, DateOnly on, DateTimeOffset? knownBefore = null)
        where T : class, IRevisionDates
    {
        ArgumentNullException.ThrowIfNull(revisions);
        return revisions
            .Where(r => r.EffectiveFrom <= on && (knownBefore is null || r.SignedAt < knownBefore))
            .OrderByDescending(r => r.EffectiveFrom)
            .ThenByDescending(r => r.SignedAt)
            .FirstOrDefault();
    }

    /// <summary>The revision in force today; the first one while a contract signed ahead of its date has none yet.</summary>
    public static T Current<T>(IReadOnlyCollection<T> revisions, DateOnly today)
        where T : class, IRevisionDates
    {
        ArgumentNullException.ThrowIfNull(revisions);
        return InForce(revisions, today) ?? revisions.MinBy(r => r.Number) ?? throw new InvalidOperationException("A contract without revisions.");
    }

    /// <summary>The latest signed revision by effective date: a new draft is made from it and may not apply before it.</summary>
    public static T Latest<T>(IReadOnlyCollection<T> revisions)
        where T : class, IRevisionDates
    {
        ArgumentNullException.ThrowIfNull(revisions);
        return revisions.OrderByDescending(r => r.EffectiveFrom).ThenByDescending(r => r.SignedAt).First();
    }
}
