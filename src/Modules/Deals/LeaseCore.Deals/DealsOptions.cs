namespace LeaseCore.Deals;

/// <summary>
/// DEAL-2, DEAL-3, DEAL-4: how long a deal may wait at each step. A reminder goes to the deal managers of its unit; the
/// timeout closes the application (a draft is withdrawn, a review is rejected, an approval expires) or, for a concluded
/// contract, reports the missing first payment. Bound from the <c>Deals</c> section.
/// </summary>
public sealed class DealsOptions
{
    public const string Section = "Deals";

    /// <summary>A draft nobody saved for this long gets a reminder.</summary>
    public TimeSpan DraftReminder { get; set; } = TimeSpan.FromDays(7);

    /// <summary>A draft nobody saved for this long is withdrawn (DEAL-2).</summary>
    public TimeSpan DraftTimeout { get; set; } = TimeSpan.FromDays(30);

    /// <summary>An application without a decision for this long gets a reminder.</summary>
    public TimeSpan ReviewReminder { get; set; } = TimeSpan.FromDays(2);

    /// <summary>An application without a decision for this long is rejected (DEAL-2).</summary>
    public TimeSpan ReviewTimeout { get; set; } = TimeSpan.FromDays(10);

    /// <summary>An approved application without a contract for this long gets a reminder.</summary>
    public TimeSpan ApprovalReminder { get; set; } = TimeSpan.FromDays(7);

    /// <summary>The approval lapses if no contract is concluded for this long (DEAL-3).</summary>
    public TimeSpan ApprovalTimeout { get; set; } = TimeSpan.FromDays(30);

    /// <summary>The first payment is reported missing this long after its date (DEAL-4).</summary>
    public TimeSpan FirstPaymentGrace { get; set; } = TimeSpan.FromDays(3);
}
