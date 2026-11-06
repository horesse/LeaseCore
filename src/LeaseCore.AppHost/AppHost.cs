using Aspire.Hosting.JavaScript;
using Aspire.Hosting.Kubernetes;

var builder = DistributedApplication.CreateBuilder(args);

// `aspire publish` writes the whole stand from this same model: as Docker Compose (docker-compose.yaml and .env with the
// parameters, docs/compose.md) or, with Deploy:Target=kubernetes, as a Helm chart (docs/kubernetes.md). CI publishes both
// as artifacts. `dotnet run` ignores them.
var kubernetes = builder.Configuration["Deploy:Target"] == "kubernetes";
if (kubernetes)
{
    // The chart is LeaseCore's, not "leasecore-apphost"; its version is Deploy:ChartVersion at publish.
    builder.AddKubernetesEnvironment("k8s")
        .WithHelm(helm => helm
            .WithChartName("leasecore")
            .WithChartVersion(builder.Configuration["Deploy:ChartVersion"] ?? "0.1.0"));
}
else
{
    builder.AddDockerComposeEnvironment("compose");
}

// PostgreSQL 17: a database per tenant with one schema per module in it (ltree for org-unit paths), and the system's
// database for what belongs to no tenant.
var postgres = builder.AddPostgres("postgres")
    .WithImageTag("17")
    .WithDataVolume("leasecore-postgres")
    // A company moves to another cluster by logical replication (docs/operations.md): the source writes the logical WAL.
    .WithArgs("-c", "wal_level=logical")
    // A browser over the database in the dashboard: Marten's event streams (origination.mt_events, contracts.mt_events),
    // the deal sagas (deals.mt_doc_deal) and Wolverine's outbox next to the EF tables of the modules.
    .WithPgWeb();

// The system's database (docs/multitenancy.md): Wolverine's cron schedules and nodes, the console's queues.
var systemDatabase = postgres.AddDatabase("system", "leasecore_system");

// The tenants, leasing companies with a database each (docs/multitenancy.md). The platform keeps their catalog
// (docs/platform.md); these two are seeded into it as working companies. demo keeps the database and the file bucket the
// stand had before tenancy, so local data survives the upgrade; neman is the second company, on the plan «Старт» without the
// org structure (its administrator sees the offer instead, X7). Every user of the realm is a member of both
// (deploy/keycloak). The companies created in the platform's admin get their databases from the platform.
Tenant[] tenants =
[
    new("demo", "Демо Лизинг", "leasecore", "corporate", Bucket: "leasecore"),
    new("neman", "Неман Лизинг", "leasecore_neman", "start"),
];
var tenantDatabases = tenants.Select(t => postgres.AddDatabase($"tenant-{t.Id}", t.Database)).ToList();
if (builder.ExecutionContext.IsPublishMode)
{
    // WithPgWeb is a dashboard-only resource; the compose stand gets the same browser as a container of its own, over
    // the first tenant's database.
    var database = tenantDatabases[0];
    builder.AddContainer("postgres-ui", "sosedoff/pgweb", "0.17.0")
        .WithHttpEndpoint(port: 8081, targetPort: 8081, name: "http")
        .WithExternalHttpEndpoints()
        .WithArgs("--bind=0.0.0.0", "--listen=8081")
        .WithEnvironment("PGWEB_DATABASE_URL", ReferenceExpression.Create($"{database.Resource.UriExpression}?sslmode=disable"))
        .WaitFor(database);
}

// CritterWatch, the console of Wolverine (docs/jobs.md): jobs, queues, dead letters. It talks to the API through two
// PostgreSQL queues, and Wolverine keeps those in the main database of the API's message store, the system's, so the
// console works there too, in schemas of its own (critterwatch, critterwatch_wolverine). The JasperFx license is optional;
// without it the console only watches (the AppHost passes JasperFx:LicenseKey from its user secrets when set).
var critterWatch = builder.AddProject<Projects.LeaseCore_CritterWatch>("critterwatch")
    .WithReference(systemDatabase, "critterwatch")
    .WaitFor(systemDatabase);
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
    .WaitFor(openfgaDatabase)
    .PublishAsKubernetesJob(weight: -1);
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

// OpenBao keeps the passwords of the companies' own database roles (docs/operations.md, «Секреты»): the platform writes
// them, LeaseCore reads them, each with an AppRole of its own. The configuration is deploy/openbao/openbao.hcl, passed in
// the environment (no bind mounts on a stand); it unseals with the static key and initialises itself on the first start.
var openbaoUnsealKey = builder.AddParameter("openbao-unseal-key", new GenerateParameterDefault { MinLength = 32, Special = false }, secret: true, persist: true);
var openbaoPlatformSecret = builder.AddParameter("openbao-platform-secret", new GenerateParameterDefault { MinLength = 32, Special = false }, secret: true, persist: true);
var openbaoLeaseCoreSecret = builder.AddParameter("openbao-leasecore-secret", new GenerateParameterDefault { MinLength = 32, Special = false }, secret: true, persist: true);
var openbao = builder.AddContainer("openbao", "openbao/openbao", "2.5.0")
    // The configuration goes in base64: the chart's values and compose's environment keep it as one plain line (no quotes,
    // no newlines, no $), and the image's entrypoint starts the server with every file of /openbao/config.
    .WithEntrypoint("sh")
    .WithArgs("-c", "printenv BAO_CONFIG | base64 -d > /openbao/config/leasecore.hcl && exec docker-entrypoint.sh server")
    .WithHttpEndpoint(targetPort: 8200, name: "http")
    .WithEnvironment("BAO_CONFIG", Convert.ToBase64String(File.ReadAllBytes(Path.Combine(builder.AppHostDirectory, "..", "..", "deploy", "openbao", "openbao.hcl"))))
    .WithEnvironment("BAO_UNSEAL_KEY", openbaoUnsealKey)
    .WithEnvironment("BAO_PLATFORM_SECRET", openbaoPlatformSecret)
    .WithEnvironment("BAO_LEASECORE_SECRET", openbaoLeaseCoreSecret)
    .WithVolume("leasecore-openbao", "/openbao/file")
    .WithHttpHealthCheck("/v1/sys/health", endpointName: "http");
ReferenceExpression OpenBao(string role, IResourceBuilder<ParameterResource> secret) =>
    ReferenceExpression.Create($"Endpoint={openbao.GetEndpoint("http")};RoleId={role};SecretId={secret}");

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
    .WithEnvironment("cluster.routing.allocation.disk.watermark.flood_stage", "512mb")
    // Helm reads a dotted name as a path into values.yaml and the chart fails to render, so every setting goes
    // as ES_SETTING_<NAME> (the image maps "_" to "." and "__" to "_").
    .WithEnvironment(context =>
    {
        foreach (var name in context.EnvironmentVariables.Keys.Where(name => name.Contains('.')).ToList())
        {
            var value = context.EnvironmentVariables[name];
            context.EnvironmentVariables.Remove(name);
            context.EnvironmentVariables["ES_SETTING_" + name.Replace("_", "__").Replace('.', '_').ToUpperInvariant()] = value;
        }
    });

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
    .WithDataVolume("leasecore-rustfs");

// In the Helm chart PostgreSQL is a CloudNativePG cluster that archives the WAL and takes nightly copies into RustFS
// (CloudNativePg.cs, docs/operations.md «Резервные копии»).
postgres.PublishAsCloudNativePg(rustfs);

// The companies' traffic goes through PgBouncer by transaction (docs/operations.md, «Пул подключений»): every process
// keeps pools per company and module, the server sees a few sessions per database. CloudNativePG's Pooler in the chart.
var pooler = postgres.AddPooler();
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
    // A published stand builds an image with the realm and the theme in it (deploy/keycloak/Dockerfile): Kubernetes has
    // no bind mounts, and the compose stand no longer needs paths into the checkout either.
    // Aspire starts Keycloak with --import-realm itself, the image only has to carry the file.
    keycloak.WithDockerfile("../../deploy/keycloak");
}

// The public addresses of the chart (docs/kubernetes.md, «Ingress»): every company's back office on its own host under one
// wildcard, the platform's admin and Keycloak on theirs. Parameters, so a cluster sets them in its values.
var authHost = kubernetes ? builder.AddParameter("auth-host", "auth.leasecore.by") : null;

// Keycloak as the browser reaches it on a stand: the issuer of the tokens and the authority the SPAs get from their
// /config.json (Web:Authority of the API and the platform). Under `dotnet run` the browser and the processes share
// http://localhost:8080, so Auth:Authority serves both.
var browserKeycloak = authHost is null
    ? ReferenceExpression.Create($"http://localhost:8080")
    : ReferenceExpression.Create($"https://{authHost}");
if (builder.ExecutionContext.IsPublishMode)
{
    // Compose and the chart run Keycloak with `start` (production mode): plain HTTP has to be allowed (TLS ends at the
    // ingress), and the issuer is the address the browser uses, while the API keeps fetching keys over the network of the
    // containers (http://keycloak:8080).
    keycloak
        .WithExternalHttpEndpoints()
        .WithEnvironment("KC_HTTP_ENABLED", "true")
        .WithEnvironment("KC_HOSTNAME_BACKCHANNEL_DYNAMIC", "true");
    if (authHost is null)
    {
        keycloak.WithEnvironment("KC_HOSTNAME", browserKeycloak);
    }
    else
    {
        keycloak
            .WithEnvironment("KC_HOSTNAME", ReferenceExpression.Create($"https://{authHost}"))
            .WithEnvironment("KC_PROXY_HEADERS", "xforwarded");
    }
}

// DOC-4: docx → PDF with LibreOffice behind Gotenberg's HTTP API; stateless, no volume.
var gotenberg = builder.AddContainer("gotenberg", "gotenberg/gotenberg", "8")
    .WithHttpEndpoint(targetPort: 3000, name: "http")
    .WithHttpHealthCheck("/health", endpointName: "http");

// The platform (docs/platform.md): the catalog of the companies, their plans and paid functions, the preparation of a new
// company. Its administrators sign in to the realm `platform` (deploy/keycloak). It creates the databases of new companies
// on the cluster `shared` (this PostgreSQL server) and their organizations in the realm `leasecore`; LeaseCore reads the
// catalog's view at start and follows its changes through Kafka.
var platformDatabase = postgres.AddDatabase("platform-db", "leasecore_platform");
// The connection strings the engineer enters in the registry of clusters are sealed under this key (ClusterSecrets): the
// platform seals them, the platform and LeaseCore open them.
var clustersKey = builder.AddParameter("clusters-key", new GenerateParameterDefault { MinLength = 40, Special = false }, secret: true, persist: true);
var platform = builder.AddProject<Projects.LeaseCore_Platform_Api>("platform")
    .WithReference(platformDatabase, "platform")
    .WithReference(postgres, "cluster-shared")
    // The platform shows the pool in the registry; it goes to the server itself.
    .WithEnvironment("ConnectionStrings__cluster-shared-pooler", poolerConnection)
    .WithEnvironment("Clusters__Key", clustersKey)
    .WithEnvironment("ConnectionStrings__openbao", OpenBao("platform", openbaoPlatformSecret))
    .WaitFor(openbao)
    // The target of a move connects to the source inside the containers' network, by the resource's name.
    .WithEnvironment("ConnectionStrings__cluster-shared-replication", ReferenceExpression.Create(
        $"Host={(kubernetes ? $"{postgres.Resource.Name}-service" : postgres.Resource.Name)};Port=5432;Username=postgres;Password={postgres.Resource.PasswordParameter}"))
    .WaitFor(platformDatabase)
    .WithClusterBackups(postgres, "shared")
    .WithEnvironment("Auth__Authority", ReferenceExpression.Create($"{keycloak.GetEndpoint("http")}/realms/platform"))
    .WithEnvironment("Platform__Keycloak__Authority", ReferenceExpression.Create($"{keycloak.GetEndpoint("http")}/realms/leasecore"))
    .WithEnvironment("Platform__Keycloak__ClientSecret", "leasecore-platform-dev-secret")
    .WithEnvironment("ConnectionStrings__kafka", builder.ExecutionContext.IsPublishMode ? KafkaCluster.NetworkBootstrapServers : KafkaCluster.HostBootstrapServers)
    .WithEnvironment("Kafka__ReplicationFactor", KafkaCluster.ReplicationFactor.ToString(System.Globalization.CultureInfo.InvariantCulture))
    .WithEnvironment("OpenApi__Enabled", "true")
    .WithUrlForEndpoint("http", _ => new ResourceUrlAnnotation { Url = "/scalar", DisplayText = "Scalar" })
    // Healthy once it answers, and it answers after its start has migrated the catalog and seeded the companies
    // (PlatformDatabase): the API reads the catalog's view at its own start and waits for this, not for the process.
    .WithHttpHealthCheck("/health")
    .WaitFor(keycloak);
foreach (var broker in kafkaBrokers)
{
    platform.WaitFor(broker);
}

// A second cluster of `dotnet run`, to try a move between clusters (C2, docs/operations.md); it joins the registry as a
// dedicated one. A stand gets its clusters from the operator (CloudNativePG, docs/kubernetes.md).
var dedicated = builder.ExecutionContext.IsPublishMode
    ? null
    : builder.AddPostgres("postgres-dedicated").WithImageTag("17").WithDataVolume("leasecore-postgres-dedicated");
if (dedicated is not null)
{
    platform.WithReference(dedicated, "cluster-dedicated").WaitFor(dedicated);
}

for (var i = 0; i < tenants.Length; i++)
{
    platform
        .WithEnvironment($"Platform__Seed__Tenants__{i}__Id", tenants[i].Id)
        .WithEnvironment($"Platform__Seed__Tenants__{i}__Name", tenants[i].Name)
        .WithEnvironment($"Platform__Seed__Tenants__{i}__Database", tenants[i].Database)
        .WithEnvironment($"Platform__Seed__Tenants__{i}__Plan", tenants[i].Plan)
        .WithEnvironment($"Platform__Seed__Tenants__{i}__Demo", "true");
    if (tenants[i].Bucket is { } bucket)
    {
        platform.WithEnvironment($"Platform__Seed__Tenants__{i}__Bucket", bucket);
    }
}

// Without a company in the host (localhost, the compose stand) the API serves this tenant; a production cluster sets it
// empty, and every company works on its own address (neman.leasecore.by).
var defaultTenant = builder.AddParameter("default-tenant", tenants[0].Id);

// One image of the API, three processes on a stand (docs/operations.md): the migrator updates the companies' databases in
// waves and exits, then the API answers requests and the worker consumes Kafka and runs the jobs. `dotnet run` keeps one
// process that does all of it, as the tests do.
IResourceBuilder<ProjectResource> Backend(string name, string role)
{
    var backend = builder.AddProject<Projects.LeaseCore_Api>(name)
        .WithEnvironment("Host__Role", role)
        .WithReference(systemDatabase)
        .WaitFor(systemDatabase)
        .WithEnvironment("Tenancy__DefaultTenant", defaultTenant)
        // The catalog of the companies is the platform's (PlatformCatalog), their databases are on the cluster `shared`.
        .WithReference(platformDatabase, "platform")
        .WithReference(postgres, "cluster-shared")
        .WithEnvironment("ConnectionStrings__cluster-shared-pooler", poolerConnection)
        .WaitFor(pooler)
        .WithEnvironment("Clusters__Key", clustersKey)
        .WithEnvironment("ConnectionStrings__openbao", OpenBao("leasecore", openbaoLeaseCoreSecret))
        .WaitFor(platform)
        // The SPA's proxy (Vite, the YARP container, an ingress) passes the browser's host in X-Forwarded-Host.
        .WithEnvironment("Tenancy__TrustForwardedHost", "true")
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

    foreach (var database in tenantDatabases)
    {
        // The seeded companies' databases exist before they are migrated.
        backend.WaitFor(database);
    }

    if (dedicated is not null)
    {
        backend.WithReference(dedicated, "cluster-dedicated");
    }

    if (!kubernetes)
    {
        // A company moved to another cluster restarts the processes (docs/operations.md): the compose stand starts them
        // again, as Kubernetes does with its pods.
        backend.PublishAsDockerComposeService((_, service) => service.Restart = role == "migrator" ? "no" : "unless-stopped");
    }

    if (!string.IsNullOrWhiteSpace(jasperFxLicense))
    {
        // Operator commands (run a job now, pause it, replay a dead letter) run in the API and check the license there.
        backend.WithEnvironment("JasperFx__LicenseKey", jasperFxLicense);
    }

    return backend;
}

var api = Backend("api", builder.ExecutionContext.IsPublishMode ? "api" : "all")
    // Healthy once it answers, after its start has migrated the companies' databases: the SPA and the demo seed wait for it.
    .WithHttpHealthCheck("/health")
    .WithExternalHttpEndpoints()
    .WithEnvironment("OpenApi__Enabled", "true")
    .WithUrlForEndpoint("http", _ => new ResourceUrlAnnotation { Url = "/scalar", DisplayText = "Scalar" });
if (builder.ExecutionContext.IsPublishMode)
{
    api.WithEnvironment("Web__Authority", ReferenceExpression.Create($"{browserKeycloak}/realms/leasecore"));
    platform.WithEnvironment("Web__Authority", ReferenceExpression.Create($"{browserKeycloak}/realms/platform"));

    // The canary is the demo company: a broken migration stops on it, before the companies of the clients.
    var migrator = Backend("migrator", "migrator")
        .WithEnvironment("Migrator__Canary", tenants[0].Id)
        .PublishAsKubernetesJob();
    var worker = Backend("worker", "worker");
    api.WaitForCompletion(migrator);
    worker.WaitForCompletion(migrator);
}
else
{
    // Locally a company can also be picked with the X-Tenant header (Scalar, curl); the token's organization is checked anyway.
    api.WithEnvironment("Tenancy__TenantHeader", "true");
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
    builder.AddProject<Projects.LeaseCore_DemoSeed>("demo-seed")
        .WithReference(api)
        .WithEnvironment("Auth__Authority", ReferenceExpression.Create($"{keycloak.GetEndpoint("http")}/realms/leasecore"))
        .WithEnvironment("DemoSeed__Tenants", string.Join(',', tenants.Select(t => t.Id)))
        .WaitFor(api)
        .WithExplicitStart();
}

// The back-office SPA (src/clients/web) in Vite dev mode; pnpm installs the clients' workspace first. Fixed, unproxied
// port: the realm allows redirects to http://localhost:5173 only. Vite proxies /api to the API through the service reference.
#pragma warning disable ASPIREJAVASCRIPT001 // PublishAsStaticWebsite is experimental, but the only way Aspire publishes a Vite app.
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

// The platform's admin SPA (src/clients/platform, docs/platform.md) the same way on port 5174, the only one the realm
// `platform` allows. One pnpm workspace: the web's installer installs it, two installs at once would race.
var platformWeb = builder.AddViteApp("platform-web", "../clients/platform")
    .WithPnpm(install: false)
    .WithEndpoint("http", endpoint =>
    {
        endpoint.Port = 5174;
        endpoint.TargetPort = 5174;
        endpoint.IsProxied = false;
    })
    .WithReference(platform)
    .WaitFor(platform)
    .WithExternalHttpEndpoints()
    .PublishAsStaticWebsite("/api", platform)
    .WithConfigRoute();
if (web.Resource.Annotations.OfType<JavaScriptPackageInstallerAnnotation>().SingleOrDefault() is { } installer)
{
    platformWeb.WaitForCompletion(builder.CreateResourceBuilder(installer.Resource));
}
#pragma warning restore ASPIREJAVASCRIPT001

if (kubernetes)
{
    // Ingresses of the chart instead of hand-written ones: the controller passes the browser's host on, the SPA's YARP
    // forwards it to the API as X-Forwarded-Host, and the API picks the company by it (docs/multitenancy.md). TLS ends at
    // the ingress with the certificates cert-manager issues for the hosts (the issuer is a parameter).
    var environment = builder.Resources.OfType<KubernetesEnvironmentResource>().Single();
    var k8s = builder.CreateResourceBuilder(environment);
    var ingressClass = builder.AddParameter("ingress-class", "nginx");
    var tlsIssuer = builder.AddParameter("tls-issuer", "letsencrypt");
    void Ingress(string name, IResourceBuilder<ParameterResource> host, EndpointReference endpoint) =>
        k8s.AddIngress(name)
            .WithIngressClass(ingressClass)
            .WithHostname(host)
            .WithPath("/", endpoint)
            .WithIngressAnnotation("cert-manager.io/cluster-issuer", tlsIssuer)
            .WithTls();

    Ingress("web-ingress", builder.AddParameter("web-host", "*.leasecore.by"), web.GetEndpoint("http"));
    Ingress("platform-ingress", builder.AddParameter("platform-host", "admin.leasecore.by"), platformWeb.GetEndpoint("http"));
    Ingress("auth-ingress", authHost!, keycloak.GetEndpoint("http"));
}

builder.Build().Run();

internal partial class Program
{
    /// <summary>The OpenFGA server; the tests start the same version (ApiFixture).</summary>
    private const string OpenFgaTag = "v1.22.0";
}

/// <summary>A company seeded into the platform's catalog: its code (the host's first label and the Keycloak organization), name, database, plan and, when it keeps an existing one, file bucket.</summary>
internal sealed record Tenant(string Id, string Name, string Database, string Plan, string? Bucket = null);

internal static class StaticWebsiteExtensions
{
    /// <summary>
    /// The SPA's build carries no /config.json (docs/kubernetes.md): the YARP container of a published SPA forwards it to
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
