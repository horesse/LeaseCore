using Aspire.Hosting.Dotnet;
using Aspire.Hosting.Pipelines;
using System.Globalization;
using System.Reflection;

const string PostgresTag = "17";
const string OpenFgaTag = "v1.22.0"; // Keep in sync with ApiFixture.
const string BrowserWeb = "http://localhost:5173";
var builder = DistributedApplication.CreateBuilder(args);
var isPublish = builder.ExecutionContext.IsPublishMode;
var appVersion = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

var compose = builder.AddDockerComposeEnvironment("compose");
// For local Compose, the push steps tag images with the names written to .env.<environment>.
compose.WithPipelineConfiguration(context =>
    context.GetSteps(WellKnownPipelineTags.PushContainerImage).RequiredBy($"prepare-{compose.Resource.Name}"));

// PostgreSQL 17 with one schema per module.
var postgres = builder.AddPostgres("postgres")
    .WithImageTag(PostgresTag)
    .WithDataVolume("leasecore-postgres");

var database = postgres.AddDatabase("leasecore");
var openfgaDatabase = postgres.AddDatabase("openfga-db", "openfga");
var keycloakDatabase = postgres.AddDatabase("keycloak-db", "keycloak");
IResourceBuilder<ContainerResource>? createDatabases = null;
if (isPublish)
{
    // Compose does not execute Aspire's run-mode PostgreSQL database creation.
    createDatabases = builder.AddContainer("postgres-init", "postgres", PostgresTag)
        .WithEnvironment("PGHOST", postgres.Resource.Name)
        .WithEnvironment("PGUSER", "postgres")
        .WithEnvironment("PGPASSWORD", postgres.Resource.PasswordParameter)
        .WithEntrypoint("sh")
        .WithArgs("-ec", """
            until pg_isready -d postgres; do sleep 1; done
            for database in "$@"; do
                exists=$(psql -d postgres -tAc "SELECT 1 FROM pg_database WHERE datname = '$database'")
                if [ "$exists" != "1" ]; then
                    createdb "$database"
                fi
            done
            """.ReplaceLineEndings("\n"), "postgres-init", database.Resource.DatabaseName, openfgaDatabase.Resource.DatabaseName,
            keycloakDatabase.Resource.DatabaseName)
        .WaitFor(postgres);

    builder.AddContainer("postgres-ui", "sosedoff/pgweb", "0.17.0")
        .WithHttpEndpoint(port: 8081, targetPort: 8081, name: "http")
        .WithExternalHttpEndpoints()
        .WithArgs("--bind=0.0.0.0", "--listen=8081")
        .WithEnvironment("PGWEB_DATABASE_URL", ReferenceExpression.Create($"{database.Resource.UriExpression}?sslmode=disable"))
        .WaitForCompletion(createDatabases);
}
else
{
    postgres.WithPgWeb();
}

// CritterWatch, the console of Wolverine (docs/jobs.md): jobs, queues, dead letters. It talks to the API through two
// PostgreSQL queues, and Wolverine keeps those in the application database, so the
// console works there too, in schemas of its own (critterwatch, critterwatch_wolverine). The JasperFx license is optional;
// without it the console only watches (the AppHost passes JasperFx:LicenseKey from its user secrets when set).
var jasperFxLicense = builder.AddParameterFromConfiguration("jasperfx-license", "JasperFx:LicenseKey", secret: true)
    .AsOptional();
var critterWatch = builder.AddDotnetProject("critterwatch", "../LeaseCore.CritterWatch/LeaseCore.CritterWatch.csproj")
    // The portable database variables would collide with Compose's CRITTERWATCH_PORT for HTTP.
    .WithEnvironment("ConnectionStrings__critterwatch", database.Resource.ConnectionStringExpression)
    .WithReferenceRelationship(database)
    .WithEnvironment("JasperFx__LicenseKey", jasperFxLicense)
    .WaitFor(database);

var redis = builder.AddRedis("redis");

// OpenFGA decides who may do what (ReBAC, docs/authorization.md): the API writes the model from deploy/openfga at start and
// keeps the tuples in step with the org structure. Its data lives in a database of its own on the same PostgreSQL server;
// `openfga migrate` creates its tables and exits, and the server starts after it. The API talks to it with a preshared key.
var openfgaKey = builder.AddParameter("openfga-key", new GenerateParameterDefault { MinLength = 32, Special = false }, secret: true, persist: true);
IResourceBuilder<ContainerResource> AddOpenFga(string name, string command) => builder.AddContainer(name, "openfga/openfga", OpenFgaTag)
    .WithArgs(command)
    .WithEnvironment("OPENFGA_DATASTORE_ENGINE", "postgres")
    .WithEnvironment("OPENFGA_DATASTORE_URI", openfgaDatabase.Resource.UriExpression);

var openfgaMigrate = AddOpenFga("openfga-migrate", "migrate")
    .WaitFor(openfgaDatabase);
if (createDatabases is not null)
{
    openfgaMigrate.WaitForCompletion(createDatabases);
    critterWatch.WaitForCompletion(createDatabases);
}
var openfga = AddOpenFga("openfga", "run")
    .WithHttpEndpoint(targetPort: 8080, name: "http")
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

// Keep the local search heap predictable alongside the rest of the development stack.
if (builder.ExecutionContext.IsRunMode)
{
    elasticsearch.WithEnvironment("ES_JAVA_OPTS", "-Xms512m -Xmx512m");
}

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
if (isPublish)
{
    // On the compose stand the letters (reset links included) are read in Mailpit's UI on http://localhost:8025.
    mailpit
        .WithEndpoint("http", endpoint => endpoint.Port = 8025)
        .WithExternalHttpEndpoints();
}

// Keycloak has its own persistent database for LDAP settings, passwords and second factors. The demo realm seeds
// fixed user IDs on first start. The login page is the Keycloakify theme from src/clients/keycloak-theme, built
// by hand into deploy/keycloak/providers (see the README there); the realm selects it with "loginTheme" and "emailTheme".
// Plain HTTP on every machine: with a trusted ASP.NET Core dev certificate (the usual Windows setup) Aspire otherwise
// moves port 8080 to HTTPS, and the SPA's authority http://localhost:8080 (public/config.json) stops answering, which
// the browser reports as a CORS error.
#pragma warning disable ASPIRECERTIFICATES001 // Experimental, but the only way to opt one container out of the dev certificate.
var keycloak = builder.AddKeycloak("keycloak", 8080)
    .WithImageTag("26.8.0")
    .WithoutHttpsCertificate()
#pragma warning restore ASPIRECERTIFICATES001
    .WithEnvironment("KC_DB", "postgres")
    .WithEnvironment("KC_DB_URL", ReferenceExpression.Create($"jdbc:postgresql://{postgres.GetEndpoint("tcp").Property(EndpointProperty.Host)}:{postgres.GetEndpoint("tcp").Property(EndpointProperty.Port)}/{keycloakDatabase.Resource.DatabaseName}"))
    .WithEnvironment("KC_DB_USERNAME", "postgres")
    .WithEnvironment("KC_DB_PASSWORD", postgres.Resource.PasswordParameter)
    .WithEnvironment("LEASECORE_APP_VERSION", appVersion)
    .WithEnvironment("LEASECORE_SUPPORT_EMAIL", builder.Configuration["Auth:SupportEmail"] ?? "")
    .WithEnvironment("LEASECORE_PRIVACY_URL", builder.Configuration["Web:PrivacyUrl"] ?? $"{BrowserWeb}/privacy.html")
    .WithEnvironment("LEASECORE_TEST_ENVIRONMENT", "true")
    // «Забыли пароль?» mails a reset link: the realm's smtpServer reads these placeholders on import (deploy/keycloak).
    .WithEnvironment("LEASECORE_SMTP_HOST", mailpit.GetEndpoint("smtp").Property(EndpointProperty.Host))
    .WithEnvironment("LEASECORE_SMTP_PORT", mailpit.GetEndpoint("smtp").Property(EndpointProperty.Port))
    .WaitFor(mailpit)
    .WaitFor(keycloakDatabase);
if (createDatabases is not null)
{
    keycloak.WaitForCompletion(createDatabases);
}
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

const string BrowserKeycloak = "http://localhost:8080";
var keycloakAuthority = ReferenceExpression.Create($"{keycloak.GetEndpoint("http")}/realms/leasecore");
if (isPublish)
{
    // Compose runs Keycloak with `start` (production mode): plain HTTP has to be allowed (TLS ends at the
    // ingress), and the issuer is the address the browser uses, while the API keeps fetching keys over the network of the
    // containers (http://keycloak:8080).
    keycloak
        .WithExternalHttpEndpoints()
        .WithEnvironment("KC_HTTP_ENABLED", "true")
        .WithEnvironment("KC_HOSTNAME_BACKCHANNEL_DYNAMIC", "true")
        .WithEnvironment("KC_HOSTNAME", BrowserKeycloak);
}

// DOC-4: docx → PDF with LibreOffice behind Gotenberg's HTTP API; stateless, no volume.
var gotenberg = builder.AddContainer("gotenberg", "gotenberg/gotenberg", "8")
    .WithHttpEndpoint(targetPort: 3000, name: "http")
    .WithHttpHealthCheck("/health", endpointName: "http");

// Compose runs the API, worker and migrator from the same image.
IResourceBuilder<T> ConfigureBackend<T>(IResourceBuilder<T> backend, string role)
    where T : IResourceWithEnvironment, IResourceWithWaitSupport
{
    backend.WithEnvironment("Host__Role", role)
        .WithEnvironment("Deployment__Profile", "Demo")
        .WithEnvironment("Database__Demo", "true")
        .WithEnvironment("ConnectionStrings__leasecore", ReferenceExpression.Create($"{poolerConnection};Database={database.Resource.DatabaseName};No Reset On Close=true"))
        .WaitFor(database)
        .WaitFor(pooler)
        .WithReference(redis)
        .WithReference(elasticsearch)
        .WithEnvironment("CritterWatch__Enabled", "true")
        .WithEnvironment("Auth__Authority", keycloakAuthority)
        .WithEnvironment("ConnectionStrings__openfga", openfga.GetEndpoint("http"))
        .WithEnvironment("Authorization__OpenFga__ApiToken", openfgaKey)
        // The API runs on the host under `dotnet run` and in the compose network after `aspire publish`.
        .WithEnvironment("ConnectionStrings__kafka", isPublish ? KafkaCluster.NetworkBootstrapServers : KafkaCluster.HostBootstrapServers)
        .WithEnvironment("Kafka__ReplicationFactor", KafkaCluster.ReplicationFactor.ToString(CultureInfo.InvariantCulture))
        .WithEnvironment("JasperFx__LicenseKey", jasperFxLicense)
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

    return backend;
}

var api = ConfigureBackend(
        builder.AddDotnetProject("api", "../LeaseCore.Api/LeaseCore.Api.csproj"),
        isPublish ? "api" : "all")
    // Healthy once it answers, after its start has prepared the application database: the SPA and the demo seed wait for it.
    .WithHttpHealthCheck("/health")
    .WithExternalHttpEndpoints()
    .WithEnvironment("OpenApi__Enabled", "true")
    .WithEnvironment("Web__WinterThemeEnabled", builder.Configuration["Web:WinterThemeEnabled"] ?? "false")
    .WithUrlForEndpoint("http", _ => new ResourceUrlAnnotation { Url = "/scalar", DisplayText = "Scalar" })
    .PublishAsDockerComposeService((_, service) => service.Restart = "unless-stopped");
if (isPublish)
{
    api.WithEnvironment("Web__Authority", $"{BrowserKeycloak}/realms/leasecore");

    // Only the project resource builds an image. The other roles reuse its Compose image.
    IResourceBuilder<ContainerResource> AddBackendRole(string role, string restart) =>
        ConfigureBackend(builder.AddContainer(role, "leasecore-api"), role)
            .WithHttpEndpoint(targetPort: 8080, name: "http")
            .WithEnvironment("ASPNETCORE_HTTP_PORTS", "8080")
            .WithEnvironment("ASPNETCORE_FORWARDEDHEADERS_ENABLED", "true")
            .WithEnvironment("OTEL_DOTNET_EXPERIMENTAL_OTLP_RETRY", "in_memory")
            .WithOtlpExporter(OtlpProtocol.Grpc)
            .PublishAsDockerComposeService((_, service) => service.Restart = restart);

    var migrator = AddBackendRole("migrator", "no");
    var worker = AddBackendRole("worker", "unless-stopped");
    api.WaitForCompletion(migrator);
    worker.WaitForCompletion(migrator);
    compose.ConfigureComposeFile(file =>
    {
        var image = file.Services[api.Resource.Name].Image;
        file.Services[migrator.Resource.Name].Image = image;
        file.Services[worker.Resource.Name].Image = image;
    });
}

// Day 13 demo data: started by hand with the ▶ button in the dashboard, fills every company of an empty stand through the
// API as the scenario users would. Includes the public demo privacy policy. Only registered for local runs.
if (builder.ExecutionContext.IsRunMode)
{
    builder.AddDotnetProject("demo-seed", "../LeaseCore.DemoSeed/LeaseCore.DemoSeed.csproj")
        .WithReference(api)
        .WithEnvironment("Auth__Authority", keycloakAuthority)
        .WaitFor(api)
        .WithExplicitStart();

    var k6Results = Path.GetFullPath(Path.Combine(builder.AppHostDirectory, "../../artifacts/k6"));
    Directory.CreateDirectory(k6Results);
    builder.AddContainer("k6", "grafana/k6", "2.3.0")
        .WithBindMount("../../tests/LeaseCore.LoadTests", "/scripts", isReadOnly: true)
        .WithBindMount(k6Results, "/results")
        .WithEnvironment("K6_NO_USAGE_REPORT", "true")
        .WithEnvironment("LEASECORE_API_URL", api.GetEndpoint("http"))
        .WithEnvironment("LEASECORE_KEYCLOAK_URL", keycloakAuthority)
        // Request the same issuer as the API on the host while reaching Keycloak on the container network.
        .WithEnvironment("LEASECORE_KEYCLOAK_HOST", new Uri(BrowserKeycloak).Authority)
        .WithEnvironment("LEASECORE_K6_PROFILE", builder.Configuration["K6:Profile"] ?? "load")
        .WithEnvironment("DEMO_PASSWORD", builder.Configuration["Performance:DemoPassword"] ?? "LeaseCore-demo-2026")
        .WithEnvironment("DEMO_CLIENT_SECRET", builder.Configuration["Performance:DemoClientSecret"] ?? "leasecore-demo-dev-secret")
        .WithArgs("run", "/scripts/api.js")
        .WaitFor(api)
        .WaitFor(keycloak)
        .WithExplicitStart();
}

// The realm allows redirects to http://localhost:5173.
if (isPublish)
{
    // Build from the pnpm workspace so the image uses the checked-in lockfile and build approvals.
    builder.AddDockerfile("web", "../clients", "web/Dockerfile")
        .WithHttpEndpoint(port: 5173, targetPort: 5000, name: "http", env: "PORT")
        .WithExternalHttpEndpoints()
        .WithReference(api)
        .WaitFor(api)
        .WithOtlpExporter(OtlpProtocol.Grpc)
        .WithEnvironment("YARP_ENABLE_STATIC_FILES", "true")
        .WithEnvironment("REVERSEPROXY__ROUTES__api__CLUSTERID", "api")
        .WithEnvironment("REVERSEPROXY__ROUTES__api__MATCH__PATH", "/api/{**catch-all}")
        .WithEnvironment("REVERSEPROXY__CLUSTERS__api__DESTINATIONS__destination1__ADDRESS", "https+http://api")
        .WithEnvironment("REVERSEPROXY__ROUTES__config__CLUSTERID", "api")
        .WithEnvironment("REVERSEPROXY__ROUTES__config__MATCH__PATH", "/config.json")
        .WithEnvironment("REVERSEPROXY__ROUTES__privacy__CLUSTERID", "api")
        .WithEnvironment("REVERSEPROXY__ROUTES__privacy__MATCH__PATH", "/privacy.html");
}
else
{
    builder.AddViteApp("web", "../clients/web")
        .WithPnpm()
        .WithEndpoint("http", endpoint =>
        {
            endpoint.Port = 5173;
            endpoint.TargetPort = 5173;
            endpoint.IsProxied = false;
        })
        .WithReference(api)
        .WaitFor(api)
        .WithExternalHttpEndpoints();
}

await builder.Build().RunAsync();
