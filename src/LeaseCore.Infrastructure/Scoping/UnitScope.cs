using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Infrastructure.Scoping;

/// <summary>
/// The caller's place in the org tree for the current request. Visibility filters read
/// <see cref="Path"/>; until the caller is resolved it points at no unit, so nothing is visible.
/// </summary>
public sealed class UnitScope
{
    /// <summary>A path no record can have: callers without a unit see nothing.</summary>
    public static readonly LTree Nowhere = new("nowhere");

    public long? UnitId { get; private set; }

    public LTree Path { get; private set; } = Nowhere;

    public bool IsResolved => UnitId is not null;

    public void Set(long unitId, LTree path)
    {
        UnitId = unitId;
        Path = path;
    }

    /// <summary>Unit of the caller, required for creating unit-owned records (ORG-3).</summary>
    public (long UnitId, LTree Path) RequireUnit() => UnitId is { } id
        ? (id, Path)
        : throw new SharedKernel.Errors.DomainException("Пользователь не привязан к подразделению.");
}
