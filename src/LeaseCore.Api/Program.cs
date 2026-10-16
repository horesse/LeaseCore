using JasperFx;
using JasperFx.Resources;
using LeaseCore.Api;
using LeaseCore.Api.Endpoints;
using LeaseCore.Billing;
using LeaseCore.Catalog;
using LeaseCore.Contracts;
using LeaseCore.Informing;
using LeaseCore.Infrastructure.Auditing;
using LeaseCore.Infrastructure.Authorization;
using LeaseCore.Infrastructure.Hosting;
using LeaseCore.Infrastructure.Jobs;
using LeaseCore.Infrastructure.Messaging;
using LeaseCore.Infrastructure.Notifications;
using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Infrastructure.Security;
using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.Infrastructure.Time;
using LeaseCore.Infrastructure.Web;
using LeaseCore.Origination;
using LeaseCore.Parties;
using LeaseCore.Products;
using LeaseCore.Reference;
using LeaseCore.Search;
using LeaseCore.SharedKernel.Security;
using Wolverine;
using Wolverine.EntityFrameworkCore;
using Wolverine.Http;
using Wolverine.Http.FluentValidation;
using Wolverine.Postgresql;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

// One image, three processes on a stand (docs/operations.md): the migrator updates the companies' databases in waves and
// exits, the API answers requests, the worker consumes Kafka and runs the jobs. `dotnet run` and the tests do all of it.
var role = HostRoles.Of(builder.Configuration);

// Every leasing company is a tenant with a database of its own (docs/multitenancy.md); a request finds its tenant by host.
builder.AddTenancy();
builder.AddBusinessTime();
builder.AddLeaseCoreAuthentication();
builder.Services.AddLeaseCoreWeb();
builder.Services.AddWolverineHttp();
builder.AddAudit();
builder.AddNotifications();
builder.AddModules();
builder.AddPlatformTopics();
builder.AddApiReference();

// Wolverine logs a failed handler as an error under the message type's name and rethrows the exception: to the caller
// of a mediator query, which expects it (no rate yet is a 404, a bad characteristic a 422), or to the error policy,
// which logs the retry and the dead letter queue under "Wolverine". Whoever gets the exception logs it once, so these
// lines only doubled it as an error. Message types live in the modules' Contracts and in Infrastructure; nothing else
// logs under their names (docs/logging.md).
foreach (var messages in Modules.Assemblies.Select(a => $"{a.GetName().Name}.Contracts.")
    .Append(typeof(LeaseCore.Platform.Contracts.TenantChanged).Namespace + ".")
    .Append(typeof(Notify).FullName!).Append(typeof(UnitMoved).FullName!).Append(typeof(UnitMoveCompleted).FullName!))
{
    builder.Logging.AddFilter(messages, LogLevel.None);
}

// Integration events go through Kafka (docs/kafka.md); every module declared its topics in AddXModule.
var kafka = KafkaSettings.From(builder.Configuration);
var topics = builder.IntegrationTopics();

// Background jobs are cron schedules of Wolverine messages (docs/jobs.md); every module declared its own in AddXModule.
var jobs = builder.RecurringJobs();

builder.UseWolverine(opts =>
{
    var connectionString = builder.Configuration.GetConnectionString(ModuleDbContextRegistration.SystemConnectionName)
        ?? throw new InvalidOperationException($"Connection string '{ModuleDbContextRegistration.SystemConnectionName}' is not configured.");

    // Durable inbox/outbox: an event leaves with the module's transaction and is saved on arrival before Kafka's offset moves on.
    // Each tenant's messages are kept in the tenant's database; the system's database keeps the schedules and the nodes.
    var store = opts.PersistMessagesWithPostgresql(connectionString, "wolverine");
    store.WithTenantDatabases(builder.Tenants());
    opts.UseTenantPerMessage();
    opts.UseEntityFrameworkCoreTransactions();
    opts.Policies.AutoApplyTransactions();
    opts.Policies.UseDurableLocalQueues();
    opts.AutoBuildMessageStorageOnStartup = AutoCreate.CreateOrUpdate;
    opts.UseLeaseCoreKafka(kafka, topics, role);
    if (role.RunsJobs())
    {
        opts.UseLeaseCoreJobs(jobs, builder.Configuration);
    }

    opts.UseCritterWatchWhenEnabled(store, builder.Configuration);

    // HTTP endpoints are Wolverine endpoints (docs/endpoints.md). A request answers 400 with the field errors of the
    // body's FluentValidation validator, as ValidationProblemDetails.
    opts.UseFluentValidationProblemDetail();

    // The request's UnitScope and CallerAccess are filled by UseCallerAccess before the endpoint runs; built anew by the
    // generated code, they would point at no unit and grant nothing (ORG-4, ORG-17). DbContexts are resolved the same way.
    opts.CodeGeneration.AlwaysUseServiceLocationFor<UnitScope>();
    opts.CodeGeneration.AlwaysUseServiceLocationFor<CallerAccess>();

    // The generated code cannot build what a factory builds (typed HTTP clients, the clients Aspire adds) or what a
    // module keeps internal behind a public interface: an endpoint or handler takes those from the container.
    foreach (var located in builder.Services
                 .Where(d => !d.IsKeyedService && !d.ServiceType.IsGenericTypeDefinition)
                 .Where(d => d.ImplementationFactory is not null || d.ImplementationType is { IsVisible: false })
                 .Select(d => d.ServiceType).Distinct())
    {
        opts.CodeGeneration.AlwaysUseServiceLocationFor(located);
    }

    // Creates what Wolverine's resources need before the listeners start: the declared Kafka topics with their
    // specification (no AutoProvision on the transport; a topic that exists is left as it is) and the message store.
    opts.Services.AddResourceSetupOnStartup();

    foreach (var assembly in Modules.Assemblies)
    {
        opts.Discovery.IncludeAssembly(assembly);
    }

    // Handlers outside the modules: CMN-4 writes the notifications modules send, ORG-11 moves a unit's records in every schema.
    opts.Discovery.IncludeType(typeof(NotifyHandler));
    opts.Discovery.IncludeType(typeof(UnitMovedHandler));

    // HTTP endpoints of the host itself (the account, the audit journal, the bell); under tests the entry assembly is the test runner.
    opts.Discovery.IncludeAssembly(typeof(AccountEndpoints).Assembly);
});

builder.Services.AddTenantMessageBus();

var app = builder.Build();

app.UseCorrelationId();
app.UseExceptionHandler();
if (role.ServesHttp())
{
    app.UseWebApp(WebApp.LeaseCoreClientId);
}

app.UseTenancy();
app.UseAuthentication();
app.UseTenantMembership();
app.UseCallerAccess();
app.UseAuthorization();
app.UseTenantFeatures();

app.MapDefaultEndpoints();

if (role is HostRole.Migrator)
{
    // The hosts start first: Marten's schema objects, Wolverine's message store and the Kafka topics are created on start.
    await app.StartAsync();
    var report = await app.Services.GetRequiredService<MigrationWaves>().RunAsync(app.Lifetime.ApplicationStopping);
    await app.StopAsync();
    return report.ExitCode;
}

// The worker answers only the health checks of its orchestrator.
if (!role.ServesHttp())
{
    await app.RunAsync();
    return 0;
}

app.MapApiReference();

app.MapWolverineEndpoints(http =>
{
    // Services come from the request's scope, where authentication and UnitScope already ran, as in Minimal API.
    http.ServiceProviderSource = ServiceProviderSource.FromHttpContextRequestServices;

    // The endpoint's messages and Marten sessions belong to the request's tenant (UseTenancy found it by host).
    http.TenantId.DetectWith(new FinbuckleTenantDetection());

    // [RequiresFeature] of an endpoint class reaches the endpoint's metadata, where UseTenantFeatures reads it.
    http.AddPolicy<RequiredFeaturePolicy>();
    http.UseFluentValidationProblemDetailMiddleware();
    http.AddParameterHandlingStrategy(new RegisteredServiceParameters(builder.Services));

    // Every endpoint's code is generated and compiled at start: a broken endpoint fails the start, not its first request.
    http.WarmUpRoutes = RouteWarmup.Eager;

    // '?page=abc' on an int answers 400 with ProblemDetails, as Minimal API did, instead of running with page = 0.
    http.RejectUnparseableQueryValues = true;
});

await app.RunAsync();
return 0;

public partial class Program;
