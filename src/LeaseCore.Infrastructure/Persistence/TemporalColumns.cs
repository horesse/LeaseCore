namespace LeaseCore.Infrastructure.Persistence;

/// <summary>
/// System-time period columns of Hindsight history tables. Named <c>sys_*</c> because business periods
/// (<c>valid_from</c>/<c>valid_to</c> of reference entries) already use Hindsight's default names.
/// </summary>
public static class TemporalColumns
{
    public const string From = "sys_from";
    public const string To = "sys_to";
}
