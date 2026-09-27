using LeaseCore.Infrastructure.Auditing;

namespace LeaseCore.Parties.Domain;

/// <summary>
/// ORG-11: one move of a unit in the tree and its background job. The tree moves at once; <see cref="CompletedAt"/>
/// is set when every module has moved its records (<see cref="Records"/> of them).
/// </summary>
[NotAudited("A job log: the move itself is audited on the unit.")]
public sealed class UnitMove
{
    private UnitMove()
    {
    }

    public long Id { get; private set; }

    public long UnitId { get; private set; }

    public string UnitName { get; private set; } = null!;

    public string FromPath { get; private set; } = null!;

    public string ToPath { get; private set; } = null!;

    public string? RequestedBy { get; private set; }

    public string? RequestedByName { get; private set; }

    public DateTimeOffset RequestedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    public int? Records { get; private set; }

    public static UnitMove Start(OrgUnit unit, string fromPath, string? by, string? byName, DateTimeOffset now) => new()
    {
        UnitId = unit.Id,
        UnitName = unit.Name,
        FromPath = fromPath,
        ToPath = unit.Path.ToString(),
        RequestedBy = by,
        RequestedByName = byName,
        RequestedAt = now,
    };

    /// <summary>Idempotent: a repeated completion keeps the first one.</summary>
    public bool Complete(int records, DateTimeOffset now)
    {
        if (CompletedAt is not null)
        {
            return false;
        }

        Records = records;
        CompletedAt = now;
        return true;
    }
}
