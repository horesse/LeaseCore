namespace LeaseCore.Infrastructure.Scoping;

/// <summary>Finds the org unit of a signed-in user by the <c>sub</c> claim (ORG-5). Implemented by Parties.</summary>
public interface IUserUnitDirectory
{
    Task<UserUnit?> FindAsync(string subject, CancellationToken cancellationToken);

    /// <summary>
    /// ORG-8: the partner a partner's account is linked to (design A3), attached to the unit that owns its party;
    /// <c>null</c> unless the account is linked to a party that is a partner.
    /// </summary>
    Task<PartnerUnit?> FindPartnerAsync(string subject, CancellationToken cancellationToken);

    /// <summary>
    /// Paths of all org units by id, as the records know them: during a move (ORG-11) the old ones, until the records
    /// of every module have followed. Turns the units OpenFGA lists into the paths the filters compare with.
    /// </summary>
    Task<IReadOnlyDictionary<long, string>> UnitPathsAsync(CancellationToken cancellationToken);

    /// <summary>Drops the cached unit and partner of an account after a transfer (ORG-2) or a change of its link (design A3).</summary>
    Task InvalidateAsync(string subject, CancellationToken cancellationToken);
}

public sealed record UserUnit(long UnitId, string Path);

/// <param name="PartyId">The partner's party.</param>
/// <param name="IsAgent">ORG-8: a partner of subtype agent, who may create applications.</param>
public sealed record PartnerUnit(long PartyId, long UnitId, string Path, bool IsAgent);
