namespace LeaseCore.Infrastructure.Persistence;

/// <summary>
/// Marks a migration that removes or narrows what the previous version still reads (docs/operations.md, «Расширить,
/// потом сузить»): a dropped or renamed column or table, a column made required or of another type. The migrator
/// updates the companies while the previous API still runs, so such a step ships only in a release after the one that
/// stopped using the old shape, and says so here. <c>MigrationSafetyTests</c> fails on an unmarked one.
/// </summary>
/// <param name="reason">Which release stopped using what this migration removes.</param>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class ContractMigrationAttribute(string reason) : Attribute
{
    public string Reason { get; } = reason;
}
