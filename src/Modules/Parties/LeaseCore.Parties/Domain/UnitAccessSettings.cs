using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Parties.Domain;

/// <summary>
/// ORG-22, design A9 «Настройки подразделений»: whether a unit takes requests of access and for how long at most. A unit
/// without settings takes them for <see cref="DefaultMaxDays"/> days.
/// </summary>
public sealed class UnitAccessSettings
{
    public const int DefaultMaxDays = 90;

    /// <summary>The longest any access is asked for: longer work is a transfer.</summary>
    public const int Limit = 366;

    private UnitAccessSettings()
    {
    }

    public long UnitId { get; private set; }

    public bool AcceptsRequests { get; private set; } = true;

    public int MaxDays { get; private set; } = DefaultMaxDays;

    public DateTimeOffset ChangedAt { get; private set; }

    public string? ChangedBy { get; private set; }

    public static UnitAccessSettings For(long unitId) => new() { UnitId = unitId };

    public void Change(bool acceptsRequests, int maxDays, string? by, DateTimeOffset now)
    {
        if (maxDays is < 1 or > Limit)
        {
            throw new DomainException($"Срок доступа по запросу: от 1 до {Limit} дней.");
        }

        AcceptsRequests = acceptsRequests;
        MaxDays = maxDays;
        ChangedAt = now;
        ChangedBy = by;
    }
}
