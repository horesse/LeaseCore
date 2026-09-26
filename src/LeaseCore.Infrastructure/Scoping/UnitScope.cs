using LeaseCore.SharedKernel.Scoping;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Infrastructure.Scoping;

/// <summary>
/// The caller's place in the org tree for the current request. Visibility filters read <see cref="Path"/> and
/// <see cref="PartnerId"/>; until the caller is resolved it points at no unit, so nothing is visible. A partner
/// (ORG-8) is attached to a unit for the records it creates, but filters see it by participation only.
/// </summary>
public sealed class UnitScope
{
    /// <summary>A path no record can have: callers without a unit see nothing.</summary>
    public static readonly LTree Nowhere = new("nowhere");

    private LTree _unitPath = Nowhere;

    public long? UnitId { get; private set; }

    /// <summary>What the unit filter compares with: the employee's unit, <see cref="Nowhere"/> for a partner.</summary>
    public LTree Path { get; private set; } = Nowhere;

    /// <summary>ORG-8: the partner's party id; <c>null</c> for an employee.</summary>
    public long? PartnerId { get; private set; }

    /// <summary>ORG-8: the partner is an agent and may create applications and bring in clients.</summary>
    public bool IsAgent { get; private set; }

    public bool IsResolved => UnitId is not null;

    public bool IsPartner => PartnerId is not null;

    public void Set(long unitId, LTree path)
    {
        UnitId = unitId;
        _unitPath = path;
        Path = path;
        PartnerId = null;
        IsAgent = false;
    }

    /// <summary>ORG-8: a partner sees only what it takes part in; what it creates goes to <paramref name="unitId"/>.</summary>
    public void SetPartner(long partnerId, long unitId, LTree unitPath, bool isAgent = false)
    {
        IsAgent = isAgent;
        UnitId = unitId;
        _unitPath = unitPath;
        Path = Nowhere;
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
            Set(viewer.UnitId, new LTree(viewer.UnitPath));
        }
    }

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
        return new Viewer(unitId, path.ToString(), PartnerId);
    }
}
