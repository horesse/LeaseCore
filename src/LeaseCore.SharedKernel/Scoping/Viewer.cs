namespace LeaseCore.SharedKernel.Scoping;

/// <summary>
/// Who reads, for visibility (ORG-4, ORG-8). An employee sees records of <see cref="VisiblePaths"/> and below; a partner
/// (<see cref="PartnerId"/> set, the party id from the token) sees only the records it takes part in, whatever their
/// unit. A Wolverine handler runs in a scope of its own, so cross-module queries carry the viewer explicitly.
/// </summary>
/// <param name="UnitId">The employee's unit, or the unit a partner is attached to (new records go there, ORG-8).</param>
/// <param name="UnitPath">ltree path of <paramref name="UnitId"/>.</param>
/// <param name="VisiblePaths">Roots of the subtrees the employee sees (OpenFGA, ORG-4, ORG-18); none for a partner.</param>
/// <param name="PartnerId">The partner's party id; <c>null</c> for an employee.</param>
public sealed record Viewer(long UnitId, string UnitPath, IReadOnlyList<string> VisiblePaths, long? PartnerId = null)
{
    public bool IsPartner => PartnerId is not null;
}
