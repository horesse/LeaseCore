namespace LeaseCore.SharedKernel.Scoping;

/// <summary>
/// Who reads, for visibility (ORG-4, ORG-8). An employee sees the records of an area in the units where they hold its
/// reading permission (<see cref="Reads"/>, by permission code: <c>party.read</c>, <c>contract.read</c>…); a partner
/// (<see cref="PartnerId"/> set) sees only the records it takes part in, whatever their unit. A Wolverine handler runs in
/// a scope of its own, so cross-module queries carry the viewer explicitly.
/// </summary>
/// <param name="UnitId">The employee's unit, or the unit a partner is attached to (new records go there, ORG-8).</param>
/// <param name="UnitPath">ltree path of <paramref name="UnitId"/>.</param>
/// <param name="Reads">The units of each reading permission (OpenFGA); none for a partner.</param>
/// <param name="Visible">The units of any reading permission: for records of no single area (employees, notifications).</param>
/// <param name="PartnerId">The partner's party id; <c>null</c> for an employee.</param>
public sealed record Viewer(long UnitId, string UnitPath, IReadOnlyDictionary<string, UnitSet> Reads, UnitSet Visible, long? PartnerId = null)
{
    public bool IsPartner => PartnerId is not null;

    /// <summary>The units where the viewer reads records of <paramref name="readPermission"/>.</summary>
    public UnitSet For(string readPermission) => Reads.GetValueOrDefault(readPermission) ?? UnitSet.Empty;

    /// <summary>A system reader of one subtree: every area of <paramref name="path"/> and below it.</summary>
    public static Viewer System(string path)
    {
        var all = new UnitSet([path], []);
        return new Viewer(0, path, Security.Permissions.Reads.ToDictionary(p => p, _ => all), all);
    }
}
