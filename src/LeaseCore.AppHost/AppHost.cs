using Aspire.Hosting.Dotnet;
using Aspire.Hosting.JavaScript;

var builder = DistributedApplication.CreateBuilder(args);

builder.AddDockerComposeEnvironment("compose");

// PostgreSQL 17 with one schema per module.
var postgres = builder.AddPostgres("postgres")
    .WithImageTag("17")
    .WithDataVolume("leasecore-postgres")
    // A browser over the database in the dashboard: Marten's event streams (origination.mt_events, contracts.mt_events),
    // the deal sagas (deals.mt_doc_deal) and Wolverine's outbox next to the EF tables of the modules.
    .WithPgWeb();

var database = postgres.AddDatabase("leasecore", "leasecore");
IResourceBuilder<ContainerResource>? createDatabases = null;
if (builder.ExecutionContext.IsPublishMode)
{
    // Compose does not execute Aspire's run-mode PostgreSQL database creation.
    createDatabases = builder.AddContainer("postgres-init", "postgres", "17")
        .WithEnvironment("PGHOST", postgres.Resource.Name)
        .WithEnvironment("PGUSER", "postgres")
        .WithEnvironment("PGPASSWORD", postgres.Resource.PasswordParameter)
        .WithEntrypoint("sh")
        .WithArgs("-ec", """
            until pg_isready -d postgres; do sleep 1; done
            for database in leasecore openfga; do
                exists=$(psql -d postgres -tAc "SELECT 1 FROM pg_database WHERE datname = '$database'")
                if [ "$exists" != "1" ]; then
                    createdb "$database"
                fi
            done
            """.ReplaceLineEndings("\n"))
        .WaitFor(postgres);
}
if (builder.ExecutionContext.IsPublishMode)
{
    builder.AddContainer("postgres-ui", "sosedoff/pgweb", "0.17.0")
        .WithHttpEndpoint(port: 8081, targetPort: 8081, name: "http")
        .WithExternalHttpEndpoints()
        .WithArgs("--bind=0.0.0.0", "--listen=8081")
        .WithEnvironment("PGWEB_DATABASE_URL", ReferenceExpression.Create($"{database.Resource.UriExpression}?sslmode=disable"))
        .WaitForCompletion(createDatabases!);
}

// CritterWatch, the console of Wolverine (docs/jobs.md): jobs, queues, dead letters. It talks to the API through two
// PostgreSQL queues, and Wolverine keeps those in the application database, so the
// console works there too, in schemas of its own (critterwatch, critterwatch_wolverine). The JasperFx license is optional;
// without it the console only watches (the AppHost passes JasperFx:LicenseKey from its user secrets when set).
var critterWatch = builder.AddDotnetProject("critterwatch", "../LeaseCore.CritterWatch/LeaseCore.CritterWatch.csproj")
    .WithReference(database, "critterwatch")
    .WaitFor(database);
var jasperFxLicense = builder.Configuration["JasperFx:LicenseKey"];

var redis = builder.AddRedis("redis");

// OpenFGA decides who may do what (ReBAC, docs/authorization.md): the API writes the model from deploy/openfga at start and
// keeps the tuples in step with the org structure. Its data lives in a database of its own on the same PostgreSQL server;
// `openfga migrate` creates its tables and exits, and the server starts after it. The API talks to it with a preshared key.
var openfgaDatabase = postgres.AddDatabase("openfga-db", "openfga");
var openfgaKey = builder.AddParameter("openfga-key", new GenerateParameterDefault { MinLength = 32, Special = false }, secret: true, persist: true);
var openfgaMigrate = builder.AddContainer("openfga-migrate", "openfga/openfga", OpenFgaTag)
    .WithArgs("migrate")
    .WithEnvironment("OPENFGA_DATASTORE_ENGINE", "postgres")
    .WithEnvironment("OPENFGA_DATASTORE_URI", openfgaDatabase.Resource.UriExpression)
    .WaitFor(openfgaDatabase);
if (createDatabases is not null)
{
    openfgaMigrate.WaitForCompletion(createDatabases);
    critterWatch.WaitForCompletion(createDatabases);
}
var openfga = builder.AddContainer("openfga", "openfga/openfga", OpenFgaTag)
    .WithArgs("run")
    .WithHttpEndpoint(targetPort: 8080, name: "http")
    .WithEnvironment("OPENFGA_DATASTORE_ENGINE", "postgres")
    .WithEnvironment("OPENFGA_DATASTORE_URI", openfgaDatabase.Resource.UriExpression)
    .WithEnvironment("OPENFGA_AUTHN_METHOD", "preshared")
    .WithEnvironment("OPENFGA_AUTHN_PRESHARED_KEYS", openfgaKey)
    .WithEnvironment("OPENFGA_PLAYGROUND_ENABLED", "false")
    .WithEnvironment("OPENFGA_LOG_FORMAT", "json")
    // ORG-23: the server's own Prometheus metrics (request and datastore latency) on /metrics; the API's side of the
    // calls is the leasecore.authorization.duration histogram in the dashboard.
    .WithHttpEndpoint(targetPort: 2112, name: "metrics")
    .WithEnvironment("OPENFGA_METRICS_ENABLED", "true")
    .WithEnvironment("OPENFGA_DATASTORE_METRICS_ENABLED", "true")
    .WithHttpHealthCheck("/healthz", endpointName: "http")
    .WaitForCompletion(openfgaMigrate);

// Kafka carries the integration events between modules: a 3-broker cluster; the API creates the topics the modules declare
// at start, so it waits until all three brokers are in the cluster (see KafkaCluster.cs and docs/kafka.md).
var kafkaBrokers = builder.AddKafkaCluster();

// Search projections are rebuildable from PostgreSQL. Absolute disk watermarks keep a
// single-node dev cluster writable on nearly full developer disks.
var elasticsearch = builder.AddElasticsearch("elasticsearch")
    .WithImageTag("8.19.23")
    .WithDataVolume("leasecore-elasticsearch")
    .WithEnvironment("cluster.routing.allocation.disk.watermark.low", "2gb")
    .WithEnvironment("cluster.routing.allocation.disk.watermark.high", "1gb")
    .WithEnvironment("cluster.routing.allocation.disk.watermark.flood_stage", "512mb");

// RustFS: S3-compatible file storage (CMN-2), the Community Toolkit integration: the S3 API on "http" with a health check
// (the API waits until it answers, not only until the container runs) and RustFS's own console on "console", a browser
// over the companies' buckets in the dashboard. The buckets themselves are the API's (FileStorage), one per company.
var rustfsAccessKey = builder.AddParameter("rustfs-access-key", "leasecore");
var rustfsSecretKey = builder.AddParameter(
    "rustfs-secret-key",
    new GenerateParameterDefault { MinLength = 24, Special = false },
    secret: true,
    persist: true);
var rustfs = builder.AddRustFs("rustfs", rustfsAccessKey, rustfsSecretKey)
    .WithImageTag("1.0.1")
    // Bind inside the container. Service DNS belongs in client connection strings.
    .WithEnvironment("RUSTFS_ADDRESS", ":9000")
    .WithEnvironment("RUSTFS_CONSOLE_ADDRESS", ":9001")
    .WithDataVolume("leasecore-rustfs");

// PgBouncer pools the application connections by transaction.
var pooler = builder.AddContainer("postgres-pooler", "edoburu/pgbouncer", "v1.26.1-p0")
    .WithEndpoint(targetPort: 5432, name: "tcp", scheme: "tcp")
    .WithEnvironment("DB_HOST", postgres.Resource.Name)
    .WithEnvironment("DB_USER", "postgres")
    .WithEnvironment("DB_PASSWORD", postgres.Resource.PasswordParameter)
    .WithEnvironment("AUTH_TYPE", "scram-sha-256")
    .WithEnvironment("POOL_MODE", "transaction")
    .WithEnvironment("MAX_PREPARED_STATEMENTS", "200")
    .WithEnvironment("IGNORE_STARTUP_PARAMETERS", "extra_float_digits")
    .WaitFor(postgres);
var poolerConnection = ReferenceExpression.Create(
    $"Host={pooler.GetEndpoint("tcp").Property(EndpointProperty.Host)};Port={pooler.GetEndpoint("tcp").Property(EndpointProperty.Port)};Username=postgres;Password={postgres.Resource.PasswordParameter}");

// Letters leave through SMTP: the API's letters to clients (Informing) and Keycloak's password-reset links. Locally Mailpit
// takes them and shows every letter in its web UI (the «mailpit» link in the dashboard); in production
// ConnectionStrings:smtp and the realm's SMTP settings point at the real server. The Community Toolkit integration gives the
// endpoints "smtp" and "http", the /livez health check and the address smtp://host:port the API reads (its connection
// string has an "Endpoint=" prefix and SMTP_* variables the API does not need, so the API gets the URI alone).
var mailpit = builder.AddMailPit("mailpit");
if (builder.ExecutionContext.IsPublishMode)
{
    // On the compose stand the letters (reset links included) are read in Mailpit's UI on http://localhost:8025.
    mailpit
        .WithEndpoint("http", endpoint => endpoint.Port = 8025)
        .WithExternalHttpEndpoints();
}

// Keycloak on a fixed port so the token issuer is stable for the browser and the API. No data volume:
// the realm in deploy/keycloak is the source of truth (fixed user ids that seeded employees refer to)
// and is imported fresh on every start. The login page is the Keycloakify theme from src/clients/keycloak-theme, built
// by hand into deploy/keycloak/providers (see the README there); the realm selects it with "loginTheme" and "emailTheme".
// Plain HTTP on every machine: with a trusted ASP.NET Core dev certificate (the usual Windows setup) Aspire otherwise
// moves port 8080 to HTTPS, and the SPA's authority http://localhost:8080 (public/config.json) stops answering, which
// the browser reports as a CORS error.
#pragma warning disable ASPIRECERTIFICATES001 // Experimental, but the only way to opt one container out of the dev certificate.
var keycloak = builder.AddKeycloak("keycloak", 8080)
    .WithImageTag("26.8.0")
    .WithoutHttpsCertificate()
#pragma warning restore ASPIRECERTIFICATES001
    // «Забыли пароль?» mails a reset link: the realm's smtpServer reads these placeholders on import (deploy/keycloak).
    .WithEnvironment("LEASECORE_SMTP_HOST", mailpit.GetEndpoint("smtp").Property(EndpointProperty.Host))
    .WithEnvironment("LEASECORE_SMTP_PORT", mailpit.GetEndpoint("smtp").Property(EndpointProperty.Port))
    .WaitFor(mailpit);
if (builder.ExecutionContext.IsRunMode)
{
    keycloak
        .WithRealmImport("../../deploy/keycloak")
        // Copied into the container when it is created, not mounted: works with a remote Docker or Podman too, and a
        // rebuilt jar recreates the container on the next start.
        .WithContainerFiles("/opt/keycloak/providers", [
            new ContainerFile
            {
                Name = "leasecore-keycloak-theme.jar",
                SourcePath = Path.Combine(builder.AppHostDirectory, "../../deploy/keycloak/providers/leasecore-keycloak-theme.jar"),
            },
        ]);
}
else
{
    // The published image includes the realm and theme (deploy/keycloak/Dockerfile).
    // Aspire starts Keycloak with --import-realm itself, the image only has to carry the file.
    keycloak.WithDockerfile("../../deploy/keycloak");
}

var browserKeycloak = ReferenceExpression.Create($"http://localhost:8080");
if (builder.ExecutionContext.IsPublishMode)
{
    // Compose runs Keycloak with `start` (production mode): plain HTTP has to be allowed (TLS ends at the
    // ingress), and the issuer is the address the browser uses, while the API keeps fetching keys over the network of the
    // containers (http://keycloak:8080).
    keycloak
        .WithExternalHttpEndpoints()
        .WithEnvironment("KC_HTTP_ENABLED", "true")
        .WithEnvironment("KC_HOSTNAME_BACKCHANNEL_DYNAMIC", "true");
    keycloak.WithEnvironment("KC_HOSTNAME", browserKeycloak);
}

// DOC-4: docx → PDF with LibreOffice behind Gotenberg's HTTP API; stateless, no volume.
var gotenberg = builder.AddContainer("gotenberg", "gotenberg/gotenberg", "8")
    .WithHttpEndpoint(targetPort: 3000, name: "http")
    .WithHttpHealthCheck("/health", endpointName: "http");

// Compose runs the API, worker and migrator from the same image.
IResourceBuilder<DotnetProjectResource> Backend(string name, string role)
{
    var backend = builder.AddDotnetProject(name, "../LeaseCore.Api/LeaseCore.Api.csproj")
        .WithEnvironment("Host__Role", role)
        .WithEnvironment("Database__Demo", "true")
        .WithEnvironment("ConnectionStrings__leasecore", ReferenceExpression.Create($"{poolerConnection};Database=leasecore;No Reset On Close=true"))
        .WaitFor(database)
        .WaitFor(pooler)
        .WithReference(redis)
        .WithReference(elasticsearch)
        .WithEnvironment("CritterWatch__Enabled", "true")
        .WithEnvironment("Auth__Authority", ReferenceExpression.Create($"{keycloak.GetEndpoint("http")}/realms/leasecore"))
        .WithEnvironment("ConnectionStrings__openfga", openfga.GetEndpoint("http"))
        .WithEnvironment("Authorization__OpenFga__ApiToken", openfgaKey)
        // The API runs on the host under `dotnet run` and in the compose network after `aspire publish`.
        .WithEnvironment("ConnectionStrings__kafka", builder.ExecutionContext.IsPublishMode ? KafkaCluster.NetworkBootstrapServers : KafkaCluster.HostBootstrapServers)
        .WithEnvironment("Kafka__ReplicationFactor", KafkaCluster.ReplicationFactor.ToString(System.Globalization.CultureInfo.InvariantCulture))
        // Employee accounts: the confidential client of the realm that checks and creates Keycloak users. The secret is the
        // development one from deploy/keycloak; a real realm gets its own through configuration.
        .WithEnvironment("Auth__Admin__ClientSecret", "leasecore-api-admin-dev-secret")
        .WithEnvironment("Storage__ServiceUrl", rustfs.Resource.PrimaryEndpoint)
        .WithEnvironment("Storage__AccessKey", rustfsAccessKey)
        .WithEnvironment("Storage__SecretKey", rustfsSecretKey)
        .WithEnvironment("ConnectionStrings__gotenberg", gotenberg.GetEndpoint("http"))
        .WithEnvironment("ConnectionStrings__smtp", mailpit.Resource.UriExpression)
        .WaitFor(redis)
        .WaitFor(openfga)
        .WaitFor(elasticsearch)
        .WaitFor(keycloak)
        .WaitFor(rustfs)
        .WaitFor(gotenberg)
        .WaitFor(mailpit)
        .WaitFor(critterWatch);
    foreach (var broker in kafkaBrokers)
    {
        backend.WaitFor(broker);
    }

    backend.PublishAsDockerComposeService((_, service) => service.Restart = role == "migrator" ? "no" : "unless-stopped");

    if (!string.IsNullOrWhiteSpace(jasperFxLicense))
    {
        // Operator commands (run a job now, pause it, replay a dead letter) run in the API and check the license there.
        backend.WithEnvironment("JasperFx__LicenseKey", jasperFxLicense);
    }

    return backend;
}

var api = Backend("api", builder.ExecutionContext.IsPublishMode ? "api" : "all")
    // Healthy once it answers, after its start has prepared the application database: the SPA and the demo seed wait for it.
    .WithHttpHealthCheck("/health")
    .WithExternalHttpEndpoints()
    .WithEnvironment("OpenApi__Enabled", "true")
    .WithUrlForEndpoint("http", _ => new ResourceUrlAnnotation { Url = "/scalar", DisplayText = "Scalar" });
if (builder.ExecutionContext.IsPublishMode)
{
    api.WithEnvironment("Web__Authority", ReferenceExpression.Create($"{browserKeycloak}/realms/leasecore"));

    var migrator = Backend("migrator", "migrator");
    var worker = Backend("worker", "worker");
    api.WaitForCompletion(migrator);
    worker.WaitForCompletion(migrator);
}
if (!string.IsNullOrWhiteSpace(jasperFxLicense))
{
    critterWatch.WithEnvironment("JasperFx__LicenseKey", jasperFxLicense);
}

// Day 13 demo data: started by hand with the ▶ button in the dashboard, fills every company of an empty stand through the
// API as the scenario users would. A company that already has the demo products is left as it is. Not part of the
// compose stand.
if (builder.ExecutionContext.IsRunMode)
{
    builder.AddDotnetProject("demo-seed", "../LeaseCore.DemoSeed/LeaseCore.DemoSeed.csproj")
        .WithReference(api)
        .WithEnvironment("Auth__Authority", ReferenceExpression.Create($"{keycloak.GetEndpoint("http")}/realms/leasecore"))
        .WaitFor(api)
        .WithExplicitStart();
}

// The back-office SPA (src/clients/web) in Vite dev mode; pnpm installs the clients' workspace first. Fixed, unproxied
// port: the realm allows redirects to http://localhost:5173 only. Vite proxies /api to the API through the service reference.
var web = builder.AddViteApp("web", "../clients/web")
    .WithPnpm()
    .WithEndpoint("http", endpoint =>
    {
        endpoint.Port = 5173;
        endpoint.TargetPort = 5173;
        endpoint.IsProxied = false;
    })
    .WithReference(api)
    .WaitFor(api)
    // Compose: the built SPA in a YARP container that also forwards /api to the API.
    .WithExternalHttpEndpoints()
    .PublishAsStaticWebsite("/api", api)
    .WithConfigRoute();

builder.Build().Run();

internal partial class Program
{
    /// <summary>The OpenFGA server; the tests start the same version (ApiFixture).</summary>
    private const string OpenFgaTag = "v1.22.0";
}


internal static class StaticWebsiteExtensions
{
    /// <summary>
    /// The SPA's build carries no /config.json (docs/compose.md): the YARP container of a published SPA forwards it to
    /// the backend next to /api, and the backend answers it with the Keycloak of the stand (WebApp). A second YARP route
    /// on the cluster <c>api</c> that PublishAsStaticWebsite declares; YARP reads its routes from these variables.
    /// </summary>
    public static IResourceBuilder<ViteAppResource> WithConfigRoute(this IResourceBuilder<ViteAppResource> web) =>
        web.ApplicationBuilder.ExecutionContext.IsPublishMode
            ? web
                .WithEnvironment("REVERSEPROXY__ROUTES__config__CLUSTERID", "api")
                .WithEnvironment("REVERSEPROXY__ROUTES__config__MATCH__PATH", "/config.json")
            : web;
}
