using LeaseCore.Parties.Domain;

namespace LeaseCore.Parties.Directory;

/// <summary>
/// ORG-13: a client as every employee may see it, whatever unit serves it: a row of the view
/// <c>parties.client_directory</c>, which selects only these columns from the parties that are clients. Nothing else of
/// the party (documents, contacts, accounts, compliance details, the full name of a person) is in the view, so no query
/// over it can leak it, and no visibility filter is needed: the view is not unit-scoped.
/// </summary>
public sealed class ClientDirectoryRow
{
    public long Id { get; private set; }

    public PartyKind Kind { get; private set; }

    /// <summary>The organization's or entrepreneur's name; a person's surname with initials.</summary>
    public string Name { get; private set; } = null!;

    public string? Unp { get; private set; }

    /// <summary>The latest compliance decision is an approval (PER-6); the decision itself stays in the full card.</summary>
    public bool ChecksPassed { get; private set; }

    /// <summary>ORG-8: an agent brought the client in; which one stays in the full card.</summary>
    public bool ViaPartner { get; private set; }

    public long UnitId { get; private set; }

    /// <summary>The serving unit's path: whether the caller sees the full card is decided by it.</summary>
    public string UnitPath { get; private set; } = null!;
}
