using CritterWatch.Services.Hosting;
using Wolverine.Postgresql;
using Wolverine.Postgresql.Transport;

// CritterWatch: the monitoring and operations console of Wolverine (docs/jobs.md). It works in the API's database, in
// schemas of its own: its event store in "critterwatch", its inbox in "critterwatch_wolverine", and the PostgreSQL queues
// it shares with the API in "critterwatch_queues" (the API names the same schema in CritterWatchMonitoring.QueueSchema).
var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

var connectionString = builder.Configuration.GetConnectionString("critterwatch")
    ?? throw new InvalidOperationException("Connection string 'critterwatch' is not configured.");

builder.AddCritterWatch(
    connectionString,
    configureWolverine: opts =>
    {
        opts.Transports.GetOrCreate<PostgresqlTransport>().TransportSchemaName = "critterwatch_queues";
        opts.ListenToPostgresqlQueue("critterwatch");
    },
    enableClusterPartitioning: false);

var app = builder.Build();

app.MapDefaultEndpoints();

// The SPA, its HTTP API (/api/critterwatch/*) and the SignalR hub. Without a JasperFx license the console is read-only
// outside Development; operator commands (run a job now, replay a dead letter) also need the license in the API.
app.UseCritterWatch();

app.Run();
