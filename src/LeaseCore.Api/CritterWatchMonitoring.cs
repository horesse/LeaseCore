using Wolverine;
using Wolverine.CritterWatch;
using Wolverine.Postgresql;

namespace LeaseCore.Api;

/// <summary>
/// Reports this Wolverine node to the CritterWatch console (src/LeaseCore.CritterWatch, docs/jobs.md): handlers, queues,
/// the job schedules, scheduled and dead-letter messages, and takes the console's commands (run a job now, pause it,
/// replay a dead letter). On only with <c>CritterWatch:Enabled</c>; Aspire sets it, the tests do not.
/// </summary>
/// <remarks>
/// The channel between the API and the console is two Wolverine PostgreSQL queues, no broker: <c>critterwatch</c>
/// (telemetry to the console) and <see cref="ControlQueue"/> (commands to the API). Wolverine keeps a PostgreSQL queue in
/// the database of the application's message store, so the console works in the leasecore database too, in schemas of its
/// own: <c>critterwatch</c> (its event store), <c>critterwatch_wolverine</c> (its inbox) and <see cref="QueueSchema"/> (the
/// queues). The API's own inbox, outbox and dead letters stay in <c>wolverine</c>.
/// </remarks>
internal static class CritterWatchMonitoring
{
    public const string EnabledKey = "CritterWatch:Enabled";

    /// <summary>The schema of the two queue tables; the console (src/LeaseCore.CritterWatch/Program.cs) names the same one.</summary>
    public const string QueueSchema = "critterwatch_queues";

    /// <summary>The console's commands to this service.</summary>
    public const string ControlQueue = "leasecore_api_control";

    public static void UseCritterWatchWhenEnabled(this WolverineOptions opts, IPostgresqlBackedPersistence store, IConfiguration configuration)
    {
        if (!configuration.GetValue<bool>(EnabledKey))
        {
            return;
        }

        store.EnableMessageTransport(transport => transport.TransportSchemaName(QueueSchema).AutoProvision());
        opts.AddCritterWatchMonitoring(new Uri("postgresql://critterwatch"), new Uri($"postgresql://{ControlQueue}"));
    }
}
