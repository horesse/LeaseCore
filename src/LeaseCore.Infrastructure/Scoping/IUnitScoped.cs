using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Infrastructure.Scoping;

/// <summary>
/// Entity owned by an org unit (ORG-3). <see cref="Persistence.ModuleDbContext"/> applies the global
/// filter <c>owner_unit_path &lt;@ @userPath</c> to every implementor (ORG-4, ORG-5).
/// </summary>
public interface IUnitScoped
{
    /// <summary>ltree path of the owning org unit, e.g. <c>hq.minsk.minsk1</c>.</summary>
    LTree OwnerUnitPath { get; }
}
