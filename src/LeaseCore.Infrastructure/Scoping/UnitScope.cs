using LeaseCore.SharedKernel.Scoping;
using LeaseCore.SharedKernel.Security;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Infrastructure.Scoping;

/// <summary>
/// The caller's place in the org tree for the current request. The units where they hold each unit permission come from
/// OpenFGA (<see cref="Authorization.CallerAccessMiddleware"/>): the reading ones decide what the visibility filters show
/// (ORG-4: <c>party.read</c> for parties, <c>contract.read</c> for contracts…), the writing ones which records the request
/// may change (ORG-19). Until the caller is resolved nothing is visible. A partner (ORG-8) is attached to a unit for the
/// records it creates, but filters see it by participation only.
/// </summary>
public sealed class UnitScope
{
    /// <summary>A path no record can have: a document query for a caller without units looks for it.</summary>
    public static readonly LTree Nowhere = new("nowhere");

    private LTree _unitPath = Nowhere;

    private Dictionary<string, UnitSet> _units = new(StringComparer.Ordinal);

    private HashSet<string> _everywhere = new(StringComparer.Ordinal);

    public long? UnitId { get; private set; }

    /// <summary>The units of any reading permission: what records of no single area (employees, notifications) follow.</summary>
    public UnitSet Visible { get; private set; } = UnitSet.Empty;

    /// <summary>ORG-8: the partner's party id; <c>null</c> for an employee.</summary>
    public long? PartnerId { get; private set; }

    /// <summary>ORG-8: the partner is an agent and may create applications and bring in clients.</summary>
    public bool IsAgent { get; private set; }

    /// <summary>
    /// ORG-19: the units whose records this request may change, when the endpoint's permission is held in some units
    /// only; <c>null</c> when the request changes whatever it sees.
    /// </summary>
    public UnitSet? WritablePaths { get; private set; }

    /// <summary>The permission that limits <see cref="WritablePaths"/>, for the message of a refusal.</summary>
    public string? WritePermission { get; private set; }

    public bool IsResolved => UnitId is not null;

    public bool IsPartner => PartnerId is not null;

    /// <summary>
    /// An employee of <paramref name="unitId"/> who holds each permission of <paramref name="units"/> there;
    /// <paramref name="everywhere"/> are the ones held in the whole company.
    /// </summary>
    public void Set(long unitId, LTree unitPath, IReadOnlyDictionary<string, UnitSet> units, UnitSet visible, IEnumerable<string> everywhere)
    {
        ArgumentNullException.ThrowIfNull(units);
        ArgumentNullException.ThrowIfNull(visible);
        UnitId = unitId;
        _unitPath = unitPath;
        _units = new Dictionary<string, UnitSet>(units, StringComparer.Ordinal);
        _everywhere = new HashSet<string>(everywhere, StringComparer.Ordinal);
        Visible = visible;
        PartnerId = null;
        IsAgent = false;
    }

    /// <summary>ORG-8: a partner sees only what it takes part in; what it creates goes to <paramref name="unitId"/>.</summary>
    public void SetPartner(long partnerId, long unitId, LTree unitPath, bool isAgent = false)
    {
        IsAgent = isAgent;
        UnitId = unitId;
        _unitPath = unitPath;
        _units = new Dictionary<string, UnitSet>(StringComparer.Ordinal);
        _everywhere = new HashSet<string>(StringComparer.Ordinal);
        Visible = UnitSet.Empty;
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
            Set(viewer.UnitId, new LTree(viewer.UnitPath), viewer.Reads, viewer.Visible, []);
        }
    }

    /// <summary>The units where the caller holds the unit permission <paramref name="permission"/>; none when not held.</summary>
    public UnitSet UnitsOf(string permission) => _units.GetValueOrDefault(permission) ?? UnitSet.Empty;

    /// <summary>The caller holds <paramref name="permission"/> for a record of <paramref name="ownerUnitPath"/>.</summary>
    public bool Holds(string permission, string ownerUnitPath) => UnitsOf(permission).Contains(ownerUnitPath);

    /// <summary>
    /// ORG-19: the request runs under <paramref name="permission"/> (the endpoint's policy), so it changes only records of
    /// the units where the caller holds it, if the caller holds it in some units only.
    /// </summary>
    public void RestrictWrites(string permission)
    {
        if (!_everywhere.Contains(permission))
        {
            WritePermission = permission;
            WritablePaths = UnitsOf(permission);
        }
    }

    /// <summary>ORG-19: the caller may change a record of <paramref name="ownerUnitPath"/> in this request.</summary>
    public bool CanWrite(string ownerUnitPath) => WritablePaths is not { } units || units.Contains(ownerUnitPath);

    /// <summary>
    /// ORG-19: a record of <paramref name="ownerUnitPath"/> is within the units of <paramref name="permission"/>, as far as
    /// the units go: whether the caller holds the permission at all is the policy's question.
    /// </summary>
    public bool CanWrite(string permission, string ownerUnitPath) =>
        _everywhere.Contains(permission) || !_units.ContainsKey(permission) || UnitsOf(permission).Contains(ownerUnitPath);

    /// <summary>ORG-19: refuses a change of a record outside the units where the caller holds the endpoint's permission.</summary>
    public void EnsureWritable(string ownerUnitPath)
    {
        if (!CanWrite(ownerUnitPath))
        {
            var label = WritePermission is { } code && Permissions.ByCode.TryGetValue(code, out var permission) ? permission.Label : WritePermission;
            throw new SharedKernel.Errors.ForbiddenException(
                $"Разрешение «{label}» у вас есть только в части подразделений: запись другого подразделения изменить нельзя.");
        }
    }

    /// <summary>ORG-4 for one record already loaded, of no single area: its unit is one the caller sees anything of.</summary>
    public bool Sees(string ownerUnitPath) => Visible.Contains(ownerUnitPath);

    /// <summary>ORG-4 for one record already loaded: the caller reads records of <paramref name="readPermission"/> in its unit.</summary>
    public bool Sees(string readPermission, string ownerUnitPath) => UnitsOf(readPermission).Contains(ownerUnitPath);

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
        return new Viewer(unitId, path.ToString(), Permissions.Reads.ToDictionary(p => p, UnitsOf, StringComparer.Ordinal), Visible, PartnerId);
    }
}
