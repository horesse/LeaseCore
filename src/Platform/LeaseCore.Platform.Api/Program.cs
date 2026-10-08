using JasperFx;
using JasperFx.Resources;
using LeaseCore.Infrastructure.Messaging;
using LeaseCore.Infrastructure.Web;
using LeaseCore.Platform.Api.Endpoints;
using LeaseCore.Platform.Api.Persistence;
using LeaseCore.Platform.Api.Provisioning;
using LeaseCore.Platform.Api.Security;
using LeaseCore.Platform.Api.Seeding;
using LeaseCore.Platform.Contracts;
using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;
using Wolverine;
using Wolverine.EntityFrameworkCore;
using Wolverine.Http;
using Wolverine.Http.FluentValidation;
using Wolverine.Postgresql;

// The platform of LeaseCore (docs/platform.md): the catalog of the leasing companies, their plans and functions, and the
// saga that prepares a new company. Its administrators sign in to the realm `platform`; LeaseCore reads the catalog's
// view at start and follows the platform's events through Kafka.
var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddPlatformSecurity();

var connectionString = builder.Configuration.GetConnectionString(PlatformConnection.Name)
    ?? throw new InvalidOperationException($"Connection string '{PlatformConnection.Name}' is not configured.");
builder.Services.AddDbContext<PlatformDbContext>(
    options => options.UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", PlatformDbContext.Schema))
        .UseSnakeCaseNamingConvention(),
    optionsLifetime: ServiceLifetime.Singleton);
builder.Services.AddHostedService<PlatformDatabase>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ClusterDatabases>();
builder.Services.AddHttpClient<KeycloakOrganizations>();

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<DomainExceptionHandler>();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.AddOpenApi();
builder.Services.AddWolverineHttp();

// The topics between the platform and LeaseCore: the catalog's changes and the requests out, LeaseCore's answers in.
builder.AddOutgoingIntegrationTopic(PlatformTopics.Tenants, PlatformTopics.Partitions, t => t.Event<TenantChanged>(e => e.Tenant.Id));
builder.AddOutgoingIntegrationTopic(PlatformTopics.Provisioning, PlatformTopics.Partitions, t => t.Event<TenantProvisioningRequested>(e => e.Tenant.Id));
builder.AddIncomingIntegrationTopic(PlatformTopics.Tenancy, PlatformTopics.Partitions, t => t
    .Event<TenantPrepared>(e => e.TenantId)
    .Event<TenantPreparationFailed>(e => e.TenantId));
var kafka = KafkaSettings.From(builder.Configuration) with
{
    ConsumerGroup = builder.Configuration["Kafka:ConsumerGroup"] ?? "leasecore-platform",
};
var topics = builder.IntegrationTopics();

builder.UseWolverine(opts =>
{
    opts.ServiceName = "leasecore-platform";

    // A typed HttpClient is built by the client factory's lambda: the saga's step gets it from the container.
    opts.CodeGeneration.AlwaysUseServiceLocationFor<KeycloakOrganizations>();

    // The saga, the outbox and the inbox live in the platform's database; the saga and the catalog commit together.
    opts.PersistMessagesWithPostgresql(connectionString, "wolverine");
    opts.UseEntityFrameworkCoreTransactions();
    opts.Policies.AutoApplyTransactions();
    opts.Policies.UseDurableLocalQueues();
    opts.AutoBuildMessageStorageOnStartup = AutoCreate.CreateOrUpdate;
    opts.UseLeaseCoreKafka(kafka, topics);

    // The steps of the preparation stay in the process, one company after another per step.
    opts.PublishMessage<StartTenantProvisioning>().ToLocalQueue("provisioning");
    opts.PublishMessage<CreateTenantDatabase>().ToLocalQueue("provisioning");
    opts.PublishMessage<CreateTenantOrganization>().ToLocalQueue("provisioning");
    opts.PublishMessage<RequestTenantPreparation>().ToLocalQueue("provisioning");
    opts.PublishMessage<RetryTenantProvisioning>().ToLocalQueue("provisioning");

    opts.UseFluentValidationProblemDetail();
    opts.Services.AddResourceSetupOnStartup();
    opts.Discovery.IncludeAssembly(typeof(TenantEndpoints).Assembly);
});

var app = builder.Build();

app.UseCorrelationId();
app.UseExceptionHandler();
app.UseAuthentication();
app.UseAuthorization();

app.MapDefaultEndpoints();
if (app.Configuration.GetValue("OpenApi:Enabled", app.Environment.IsDevelopment()))
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.MapWolverineEndpoints(http =>
{
    http.ServiceProviderSource = ServiceProviderSource.FromHttpContextRequestServices;
    http.UseFluentValidationProblemDetailMiddleware();
    http.WarmUpRoutes = RouteWarmup.Eager;
    http.RejectUnparseableQueryValues = true;
});

app.Run();
