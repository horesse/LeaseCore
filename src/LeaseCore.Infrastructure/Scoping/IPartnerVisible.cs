namespace LeaseCore.Infrastructure.Scoping;

/// <summary>
/// A unit-owned record a partner may see (ORG-8): <see cref="Persistence.ModuleDbContext"/> widens the visibility
/// filter to <c>owner_unit_path &lt;@ @userPath OR @partnerId = ANY(partner_ids)</c>.
/// </summary>
public interface IPartnerVisible : IUnitScoped
{
    /// <summary>Party ids of the partners taking part: suppliers and agents of a deal, the agent who brought a client.</summary>
    long[] PartnerIds { get; }
}
