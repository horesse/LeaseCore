using JasperFx;
using LeaseCore.Api;
using LeaseCore.Billing;
using LeaseCore.Catalog;
using LeaseCore.Contracts;
using LeaseCore.Infrastructure.Auditing;
using LeaseCore.Infrastructure.Messaging;
using LeaseCore.Infrastructure.Notifications;
using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Infrastructure.Security;
using LeaseCore.Infrastructure.Web;
using LeaseCore.Origination;
using LeaseCore.Parties;
using LeaseCore.Products;
using LeaseCore.Reference;
using LeaseCore.Search;
using LeaseCore.SharedKernel.Security;
using Wolverine;
using Wolverine.EntityFrameworkCore;
using Wolverine.Postgresql;

// `kafka-topics`: create the topics the modules declared and exit, without the web host (no database, no Keycloak needed).
// AppHost runs it before the API starts, an operator on a real cluster; see docs/kafka.md.
if (args is ["kafka-topics"])
{
    var tool = Host.CreateApplicationBuilder(args);
    tool.AddModules();
    var toolSettings = KafkaSettings.From(tool.Configuration);
    using var loggers = LoggerFactory.Create(logging => logging.AddSimpleConsole());
    await new KafkaTopicsProvisioner(toolSettings, tool.IntegrationTopics(), loggers.CreateLogger<KafkaTopicsProvisioner>()).EnsureAsync(CancellationToken.None);
    return;
}

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddLeaseCoreAuthentication();
builder.Services.AddLeaseCoreWeb();
builder.AddAudit();
builder.AddNotifications();
builder.AddModules();
builder.AddApiReference();

// Wolverine logs a failed handler as an error under the message type's name and rethrows the exception: to the caller
// of a mediator query, which expects it (no rate yet is a 404, a bad characteristic a 422), or to the error policy,
// which logs the retry and the dead letter queue under "Wolverine". Whoever gets the exception logs it once, so these
// lines only doubled it as an error. Message types live in the modules' Contracts and in Infrastructure; nothing else
// logs under their names (docs/logging.md).
foreach (var messages in Modules.Assemblies.Select(a => $"{a.GetName().Name}.Contracts.")
    .Append(typeof(Notify).FullName!).Append(typeof(UnitMoved).FullName!).Append(typeof(UnitMoveCompleted).FullName!))
{
    builder.Logging.AddFilter(messages, LogLevel.None);
}

// Integration events go through Kafka (docs/kafka.md); every module declared its topics in AddXModule. Topics are created
// outside the application (`dotnet LeaseCore.Api.dll kafka-topics`); the check stops the start when one is missing, so it
// is registered before Wolverine's own hosted services.
var kafka = KafkaSettings.From(builder.Configuration);
var topics = builder.IntegrationTopics();
builder.Services.AddKafkaTopicsCheck(kafka);

builder.UseWolverine(opts =>
{
    var connectionString = builder.Configuration.GetConnectionString(ModuleDbContextRegistration.ConnectionName)
        ?? throw new InvalidOperationException($"Connection string '{ModuleDbContextRegistration.ConnectionName}' is not configured.");

    // Durable inbox/outbox: an event leaves with the module's transaction and is saved on arrival before Kafka's offset moves on.
    opts.PersistMessagesWithPostgresql(connectionString, "wolverine");
    opts.UseEntityFrameworkCoreTransactions();
    opts.Policies.AutoApplyTransactions();
    opts.Policies.UseDurableLocalQueues();
    opts.AutoBuildMessageStorageOnStartup = AutoCreate.CreateOrUpdate;
    opts.UseLeaseCoreKafka(kafka, topics);

    foreach (var assembly in Modules.Assemblies)
    {
        opts.Discovery.IncludeAssembly(assembly);
    }

    // Handlers outside the modules: CMN-4 writes the notifications modules send, ORG-11 moves a unit's records in every schema.
    opts.Discovery.IncludeType(typeof(NotifyHandler));
    opts.Discovery.IncludeType(typeof(UnitMovedHandler));
});

var app = builder.Build();

app.UseCorrelationId();
app.UseExceptionHandler();
app.UseWebApp();
app.UseAuthentication();
app.UseUnitScope();
app.UseAuthorization();

app.MapDefaultEndpoints();
app.MapApiReference();

app.MapGet("/api/me", (HttpContext http) => Results.Ok(new
{
    Subject = http.User.FindFirst("sub")?.Value,
    UserName = http.User.Identity?.Name,
    PartyId = http.User.FindFirst("party_id")?.Value,
    Roles = http.User.FindAll("roles").Select(c => c.Value).Order().ToArray(),
}))
.RequireAuthorization(Policies.Authenticated)
.WithName("GetCurrentUser")
.WithTags("Account");

app.MapPartiesEndpoints();
app.MapReferenceEndpoints();
app.MapCatalogEndpoints();
app.MapProductsEndpoints();
app.MapOriginationEndpoints();
app.MapContractsEndpoints();
app.MapBillingEndpoints();
app.MapSearchEndpoints();
app.MapAuditEndpoints();
app.MapNotificationEndpoints();

app.Run();

public partial class Program;
