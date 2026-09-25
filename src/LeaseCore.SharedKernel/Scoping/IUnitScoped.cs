namespace LeaseCore.SharedKernel.Scoping;

/// <summary>
/// Entity owned by an org unit (ORG-3). The global query filter
/// <c>owner_unit_path &lt;@ @userPath</c> is applied to every implementor (ORG-5).
/// </summary>
public interface IUnitScoped
{
    /// <summary>ltree path of the owning org unit, e.g. <c>hq.minsk.minsk1</c>.</summary>
    string OwnerUnitPath { get; }
}
