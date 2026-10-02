using LeaseCore.SharedKernel.Scoping;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Infrastructure.Scoping;

/// <summary>
/// The caller's place in the org tree for the current request. Visibility filters read <see cref="Paths"/> and
/// <see cref="PartnerId"/>; until the caller is resolved there are no paths, so nothing is visible. The paths are the
/// roots of the subtrees OpenFGA says the employee sees: their own unit, or wider by a grant (ORG-4, ORG-18). A partner
/// (ORG-8) is attached to a unit for the records it creates, but filters see it by participation only.
/// </summary>
public sealed class UnitScope
{
    /// <summary>A path no record can have: a document query for a caller without paths looks for it.</summary>
    public static readonly LTree Nowhere = new("nowhere");

    private LTree _unitPath = Nowhere;

    public long? UnitId { get; private set; }

    /// <summary>Roots of the subtrees the caller sees, none for a partner; a record of a root or below one is visible.</summary>
    public IReadOnlyList<LTree> Paths { get; private set; } = [];

    /// <summary>ORG-8: the partner's party id; <c>null</c> for an employee.</summary>
    public long? PartnerId { get; private set; }

    /// <summary>ORG-8: the partner is an agent and may create applications and bring in clients.</summary>
    public bool IsAgent { get; private set; }

    public bool IsResolved => UnitId is not null;

    public bool IsPartner => PartnerId is not null;

    /// <summary>An employee of <paramref name="unitId"/> who sees the subtrees of <paramref name="visible"/>.</summary>
    public void Set(long unitId, LTree unitPath, IReadOnlyList<LTree> visible)
    {
        ArgumentNullException.ThrowIfNull(visible);
        UnitId = unitId;
        _unitPath = unitPath;
        Paths = visible;
        PartnerId = null;
        IsAgent = false;
    }

    /// <summary>ORG-8: a partner sees only what it takes part in; what it creates goes to <paramref name="unitId"/>.</summary>
    public void SetPartner(long partnerId, long unitId, LTree unitPath, bool isAgent = false)
    {
        IsAgent = isAgent;
        UnitId = unitId;
        _unitPath = unitPath;
        Paths = [];
        PartnerId = partnerId;
    }

    public void Set(Viewer viewer)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        if (viewer.PartnerId is { } partnerId)
        {
            SetPartner(partnerId, viewer.UnitId, new LTree(viewer.UnitPath));
        }
        else
        {
            Set(viewer.UnitId, new LTree(viewer.UnitPath), viewer.VisiblePaths.Select(p => new LTree(p)).ToArray());
        }
    }

    /// <summary>ORG-4 for one record already loaded: its unit is one of <see cref="Paths"/> or below one.</summary>
    public bool Sees(string ownerUnitPath) => Paths.Any(p => UnitPaths.IsWithin(ownerUnitPath, p.ToString()));

    /// <summary>Unit of the caller, required for creating unit-owned records (ORG-3, ORG-8).</summary>
    public (long UnitId, LTree Path) RequireUnit() => UnitId is { } id
        ? (id, _unitPath)
        : throw new SharedKernel.Errors.DomainException("Пользователь не привязан к подразделению.");

    /// <summary>ORG-8: a partner who is not an agent may only look; an agent creates applications and clients.</summary>
    public void EnsureNotSupplierPartner()
    {
        if (IsPartner && !IsAgent)
        {
            throw new SharedKernel.Errors.ForbiddenException("Создавать заявления и клиентов может только партнёр-агент.");
        }
    }

    /// <summary>The caller as cross-module queries carry it.</summary>
    public Viewer RequireViewer()
    {
        var (unitId, path) = RequireUnit();
        return new Viewer(unitId, path.ToString(), Paths.Select(p => p.ToString()).ToArray(), PartnerId);
    }
}
