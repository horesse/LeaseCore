namespace LeaseCore.Origination.Contracts;

/// <summary>How the deal closes an application it gave up on (DEAL-2, DEAL-3).</summary>
public enum ApplicationClosure
{
    /// <summary>Not decided in time, or the client failed compliance: «отклонено».</summary>
    Reject = 1,

    /// <summary>A draft nobody touched for too long: «отозвано».</summary>
    Abandon,

    /// <summary>Approved, but no contract was concluded in time: «истёк срок».</summary>
    Expire,
}

/// <summary>
/// A command of the deal (LeaseCore.Deals) to Origination: close the application with a reason. It goes through
/// Origination's durable local queue, not Kafka: a command has one receiver. An application that has already moved
/// on (approved, contracted) is left as it is, so a late command does no harm.
/// </summary>
/// <param name="ExpectedStatus">The status the deal saw when it decided; the command applies only while the application is still in it.</param>
public sealed record CloseApplication(long ApplicationId, ApplicationClosure Closure, ApplicationState ExpectedStatus, string Reason);
