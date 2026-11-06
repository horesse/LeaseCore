extern alias platform;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;
using LeaseCore.Api.IntegrationTests;
using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.Parties.Egr;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using platform::LeaseCore.Platform.Api.Persistence;
using Testcontainers.Keycloak;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(ApiFixture))]

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// Runs the API against real PostgreSQL, real RustFS (CMN-2 files) and a real Keycloak with the repository realm
/// (deploy/keycloak) and login theme, so tokens and the login page are exactly as in local development.
/// The API listens on a real port and serves the built SPA (src/clients/web/dist), so the Playwright
/// scenarios sign in through Keycloak exactly as a user does.
/// </summary>
public sealed class ApiFixture : IAsyncLifetime
{
    public const string Realm = "leasecore";
    public const string DevPassword = "dev";

    /// <summary>The realm's client for employee accounts (deploy/keycloak).</summary>
    public const string AdminClientSecret = "leasecore-api-admin-dev-secret";

    /// <summary>The OpenFGA server of the AppHost; <see cref="AuthorizationModelTests"/> runs the CLI of the same line.</summary>
    public const string OpenFgaImage = "openfga/openfga:v1.22.0";

    private const string StorageAccessKey = "leasecore";
    private const string StorageSecretKey = "leasecore-test-secret";

    // Every company is a database with connection pools of its own (EF, Marten, Wolverine), and PlatformTests add
    // companies to the three of the configuration: the default 100 connections run out.
    // It is also the source of the moves between clusters (MoveTests): the logical WAL, and a name the second server
    // reaches it by.
    private readonly PostgreSqlContainer _postgres;

    // The second cluster, `second`: the target of the moves (docs/operations.md).
    private readonly PostgreSqlContainer _second;

    private readonly IContainer _rustfs = new ContainerBuilder("rustfs/rustfs:1.0.1")
        .WithPortBinding(9000, true)
        .WithEnvironment("RUSTFS_ACCESS_KEY", StorageAccessKey)
        .WithEnvironment("RUSTFS_SECRET_KEY", StorageSecretKey)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(9000).ForPath("/health")))
        .Build();

    // SRC-1: the contract register. Security off: a single-node test cluster on a random port.
    private readonly IContainer _elasticsearch = new ContainerBuilder("elasticsearch:8.19.23")
        .WithPortBinding(9200, true)
        .WithEnvironment("discovery.type", "single-node")
        .WithEnvironment("xpack.security.enabled", "false")
        .WithEnvironment("ES_JAVA_OPTS", "-Xms512m -Xmx512m")
        .WithEnvironment("cluster.routing.allocation.disk.threshold_enabled", "false")
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(9200).ForPath("/_cluster/health")))
        .Build();

    // The places of data of the cluster `second` (docs/operations.md, «Места данных»): a company moved there takes its files
    // and its index along. A smaller heap than the main Elasticsearch: it holds the moved companies' indexes only.
    private readonly IContainer _secondRustfs = new ContainerBuilder("rustfs/rustfs:1.0.1")
        .WithPortBinding(9000, true)
        .WithEnvironment("RUSTFS_ACCESS_KEY", StorageAccessKey)
        .WithEnvironment("RUSTFS_SECRET_KEY", StorageSecretKey)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(9000).ForPath("/health")))
        .Build();

    private readonly IContainer _secondElasticsearch = new ContainerBuilder("elasticsearch:8.19.23")
        .WithPortBinding(9200, true)
        .WithEnvironment("discovery.type", "single-node")
        .WithEnvironment("xpack.security.enabled", "false")
        .WithEnvironment("ES_JAVA_OPTS", "-Xms256m -Xmx256m")
        .WithEnvironment("cluster.routing.allocation.disk.threshold_enabled", "false")
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(9200).ForPath("/_cluster/health")))
        .Build();

    // Integration events: one KRaft broker. Production runs three (AppHost); here the replication factor is 1 and the topics
    // are created by the API at start from the modules' declarations, as there. The host port is picked first: a broker advertises the address the client dials.
    private readonly int _kafkaPort = FreePort();

    private readonly IContainer _kafka;

    // The pool of connections in front of `shared` (docs/operations.md, «Пул подключений»): the companies' traffic goes
    // through it by transaction, as on the stand; the platform, the migrations of the system and the tests' own checks
    // reach the server directly.
    private readonly IContainer _pooler;

    // OpenBao keeps the passwords of the companies' roles (docs/operations.md, «Секреты»), configured as on the stand.
    private readonly IContainer _openbao = new ContainerBuilder("openbao/openbao:2.5.0")
        .WithPortBinding(8200, true)
        .WithEnvironment("BAO_LOCAL_CONFIG", File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "openbao", "openbao.hcl")))
        .WithEnvironment("BAO_UNSEAL_KEY", Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)))
        .WithEnvironment("BAO_PLATFORM_SECRET", OpenBaoPlatformSecret)
        .WithEnvironment("BAO_LEASECORE_SECRET", OpenBaoLeaseCoreSecret)
        .WithCommand("server")
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(8200).ForPath("/v1/sys/health")))
        .Build();

    // DOC-4: the PDF converter. LibreOffice starts with the container and is never restarted: a cold start inside a request
    // under the load of the parallel tests outlasts the API's 10 s attempt timeout.
    private readonly IContainer _gotenberg = new ContainerBuilder("gotenberg/gotenberg:8")
        // LibreOffice starts in about 15 s alone and longer next to the other containers: past Gotenberg's 20 s it exits.
        .WithCommand("gotenberg", "--libreoffice-auto-start=true", "--libreoffice-restart-after=0", "--libreoffice-start-timeout=90s", "--api-start-timeout=120s")
        .WithPortBinding(3000, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(3000).ForPath("/health")))
        .Build();

    // Keycloak reaches Mailpit by name, as in the AppHost: the realm's SMTP server is mailpit:1025.
    private readonly INetwork _network = new NetworkBuilder().Build();

    // Informing and Keycloak's password-reset links: the SMTP server letters go to; the tests read them through Mailpit's API.
    private readonly IContainer _mailpit;

    // ORG-17: OpenFGA, the version the AppHost runs, with its in-memory store: the API creates the store and writes the model at start.
    private readonly IContainer _openfga = new ContainerBuilder(OpenFgaImage)
        .WithCommand("run")
        .WithPortBinding(8080, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(8080).ForPath("/healthz")))
        .Build();

    // Picked before Keycloak starts: the realm must list the SPA's redirect URI on this port.
    private readonly int _webPort = FreePort();

    // The same for the platform's admin SPA in the realm `platform`.
    private readonly int _platformWebPort = FreePort();

    private readonly KeycloakContainer _keycloak;

    private WebApplicationFactory<Program>? _factory;

    private WebApplicationFactory<PlatformDbContext>? _platform;

    public ApiFixture()
    {
        _postgres = new PostgreSqlBuilder("postgres:17")
            .WithDatabase("leasecore")
            .WithCommand("-c", "max_connections=500", "-c", "wal_level=logical")
            .WithNetwork(_network)
            .WithNetworkAliases("postgres")
            .Build();
        _second = new PostgreSqlBuilder("postgres:17")
            .WithDatabase("leasecore")
            .WithCommand("-c", "max_connections=200")
            .WithNetwork(_network)
            .Build();
        _pooler = new ContainerBuilder(PoolerImage)
            .WithPortBinding(5432, true)
            .WithEnvironment("DB_HOST", "postgres")
            .WithEnvironment("DB_USER", "postgres")
            .WithEnvironment("DB_PASSWORD", "postgres")
            .WithEnvironment("AUTH_TYPE", "scram-sha-256")
            .WithEnvironment("POOL_MODE", "transaction")
            .WithEnvironment("MAX_CLIENT_CONN", "5000")
            .WithEnvironment("DEFAULT_POOL_SIZE", "10")
            .WithEnvironment("MAX_PREPARED_STATEMENTS", "200")
            .WithEnvironment("SERVER_IDLE_TIMEOUT", "60")
            .WithEnvironment("IGNORE_STARTUP_PARAMETERS", "extra_float_digits")
            .WithNetwork(_network)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilInternalTcpPortIsAvailable(5432))
            .Build();
        _kafka = new ContainerBuilder("apache/kafka:4.3.1")
            .WithPortBinding(_kafkaPort, _kafkaPort)
            .WithEnvironment("CLUSTER_ID", "tlcy7wFfQJOeCfN4kqU6xA")
            .WithEnvironment("KAFKA_NODE_ID", "1")
            .WithEnvironment("KAFKA_PROCESS_ROLES", "broker,controller")
            .WithEnvironment("KAFKA_CONTROLLER_QUORUM_VOTERS", "1@localhost:9093")
            .WithEnvironment("KAFKA_CONTROLLER_LISTENER_NAMES", "CONTROLLER")
            .WithEnvironment("KAFKA_LISTENERS", $"INTERNAL://:9092,CONTROLLER://:9093,EXTERNAL://:{_kafkaPort}")
            .WithEnvironment("KAFKA_ADVERTISED_LISTENERS", $"INTERNAL://localhost:9092,EXTERNAL://localhost:{_kafkaPort}")
            .WithEnvironment("KAFKA_LISTENER_SECURITY_PROTOCOL_MAP", "INTERNAL:PLAINTEXT,CONTROLLER:PLAINTEXT,EXTERNAL:PLAINTEXT")
            .WithEnvironment("KAFKA_INTER_BROKER_LISTENER_NAME", "INTERNAL")
            .WithEnvironment("KAFKA_AUTO_CREATE_TOPICS_ENABLE", "false")
            .WithEnvironment("KAFKA_OFFSETS_TOPIC_REPLICATION_FACTOR", "1")
            .WithEnvironment("KAFKA_TRANSACTION_STATE_LOG_REPLICATION_FACTOR", "1")
            .WithEnvironment("KAFKA_TRANSACTION_STATE_LOG_MIN_ISR", "1")
            .WithEnvironment("KAFKA_GROUP_INITIAL_REBALANCE_DELAY_MS", "0")
            .WithEnvironment("KAFKA_HEAP_OPTS", "-Xms256m -Xmx256m")
            .WithWaitStrategy(Wait.ForUnixContainer().UntilCommandIsCompleted("/opt/kafka/bin/kafka-broker-api-versions.sh", "--bootstrap-server", "localhost:9092"))
            .Build();
        _mailpit = new ContainerBuilder("axllent/mailpit:v1.31.2")
            .WithNetwork(_network)
            .WithNetworkAliases("mailpit")
            .WithPortBinding(1025, true)
            .WithPortBinding(8025, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(8025).ForPath("/livez")))
            .Build();
        _keycloak = new KeycloakBuilder("keycloak/keycloak:26.8.0")
            .WithNetwork(_network)
            .WithEnvironment("LEASECORE_SMTP_HOST", "mailpit")
            .WithEnvironment("LEASECORE_SMTP_PORT", "1025")
            .WithResourceMapping(RealmWithRedirect(WebAddress), "/opt/keycloak/data/import/leasecore-realm.json")
            .WithResourceMapping(PlatformRealmWithRedirect(PlatformWebAddress), "/opt/keycloak/data/import/platform-realm.json")
            .WithResourceMapping(new FileInfo(Path.Combine(AppContext.BaseDirectory, "keycloak", "leasecore-keycloak-theme.jar")), "/opt/keycloak/providers/")
            .WithCommand("--import-realm")
            .Build();
    }

    /// <summary>
    /// The API's clock. It runs with real time; E5 moves it forward, which is only safe in a collection that runs alone
    /// (<see cref="ClockCollection"/>).
    /// </summary>
    public TestClock Clock { get; } = new();

    /// <summary>What the API wrote to the security log (<c>LeaseCore.Security</c>).</summary>
    public LogSink SecurityLog { get; } = new("LeaseCore.Security");

    public WebApplicationFactory<Program> Factory => _factory ?? throw new InvalidOperationException("Fixture is not initialized.");

    public async ValueTask InitializeAsync()
    {
        await _network.CreateAsync();
        await Task.WhenAll(_postgres.StartAsync(), _keycloak.StartAsync(), _rustfs.StartAsync(), _elasticsearch.StartAsync(), _gotenberg.StartAsync(), _kafka.StartAsync(), _mailpit.StartAsync(), _openfga.StartAsync(), _second.StartAsync(), _secondRustfs.StartAsync(), _secondElasticsearch.StartAsync(), _openbao.StartAsync());
        await _pooler.StartAsync();

        // Three companies (docs/multitenancy.md): the tests work in demo, the default tenant of a host without a company in
        // it; neman is the second database the isolation tests write to; lida is the company whose status and plan
        // TenantStatusTests change. Wolverine's own tables live in the system database.
        await CreateDatabasesAsync("leasecore_system", "leasecore_neman", "leasecore_lida", "leasecore_platform");

        // Program reads configuration while building, so pass it through the environment.
        Environment.SetEnvironmentVariable("ConnectionStrings__system", Database("leasecore_system"));
        Environment.SetEnvironmentVariable($"ConnectionStrings__{TenantCatalog.ConnectionName(DemoTenant)}", Pooled("leasecore"));
        Environment.SetEnvironmentVariable($"ConnectionStrings__{TenantCatalog.ConnectionName(NemanTenant)}", Pooled("leasecore_neman"));
        Environment.SetEnvironmentVariable("Tenancy__Tenants__0__Id", DemoTenant);
        Environment.SetEnvironmentVariable("Tenancy__Tenants__0__Name", "Демо Лизинг");
        Environment.SetEnvironmentVariable("Tenancy__Tenants__1__Id", NemanTenant);
        Environment.SetEnvironmentVariable("Tenancy__Tenants__1__Name", "Неман Лизинг");
        Environment.SetEnvironmentVariable($"ConnectionStrings__{TenantCatalog.ConnectionName(LidaTenant)}", Pooled("leasecore_lida"));
        Environment.SetEnvironmentVariable("Tenancy__Tenants__2__Id", LidaTenant);
        Environment.SetEnvironmentVariable("Tenancy__Tenants__2__Name", "Лида Лизинг");
        Environment.SetEnvironmentVariable("Tenancy__DefaultTenant", DemoTenant);
        Environment.SetEnvironmentVariable("Tenancy__TenantHeader", "true");
        Environment.SetEnvironmentVariable("Auth__Authority", Authority);
        Environment.SetEnvironmentVariable("Auth__RequireHttpsMetadata", "false");
        Environment.SetEnvironmentVariable("Auth__Admin__ClientSecret", AdminClientSecret);
        Environment.SetEnvironmentVariable("Reference__Nbrb__Enabled", "false");
        Environment.SetEnvironmentVariable("Web__Root", WebRoot());
        Environment.SetEnvironmentVariable("Storage__ServiceUrl", $"http://{_rustfs.Hostname}:{_rustfs.GetMappedPublicPort(9000)}");
        Environment.SetEnvironmentVariable("Storage__AccessKey", StorageAccessKey);
        Environment.SetEnvironmentVariable("Storage__SecretKey", StorageSecretKey);
        Environment.SetEnvironmentVariable("ConnectionStrings__kafka", KafkaBootstrapServers);
        Environment.SetEnvironmentVariable("ConnectionStrings__openfga", OpenFgaAddress.ToString());
        Environment.SetEnvironmentVariable("Kafka__ReplicationFactor", "1");
        Environment.SetEnvironmentVariable("ConnectionStrings__gotenberg", $"http://{_gotenberg.Hostname}:{_gotenberg.GetMappedPublicPort(3000)}");
        Environment.SetEnvironmentVariable("ConnectionStrings__elasticsearch", $"http://{_elasticsearch.Hostname}:{_elasticsearch.GetMappedPublicPort(9200)}");

        Environment.SetEnvironmentVariable("ConnectionStrings__smtp", $"smtp://{_mailpit.Hostname}:{_mailpit.GetMappedPublicPort(1025)}");

        // The companies the platform creates live on its cluster `shared`, this server (docs/platform.md).
        Environment.SetEnvironmentVariable($"ConnectionStrings__{TenantCatalog.ClusterConnectionName("shared")}", _postgres.GetConnectionString());
        Environment.SetEnvironmentVariable($"ConnectionStrings__{TenantCatalog.PoolerConnectionName("shared")}", Pooled("postgres"));

        // The cluster a company moves to; it subscribes to `shared` inside the containers' network. The processes keep running
        // after a move here: a test has no orchestrator to start them again.
        Environment.SetEnvironmentVariable($"ConnectionStrings__{TenantCatalog.ClusterConnectionName(SecondCluster)}", _second.GetConnectionString());
        Environment.SetEnvironmentVariable(
            $"ConnectionStrings__{TenantCatalog.ClusterConnectionName("shared")}-replication", "Host=postgres;Port=5432;Username=postgres;Password=postgres");
        Environment.SetEnvironmentVariable($"ConnectionStrings__{DataSites.StorageConnectionName(SecondCluster)}", SecondStorage);
        Environment.SetEnvironmentVariable($"ConnectionStrings__{DataSites.SearchConnectionName(SecondCluster)}", SecondSearch);
        Environment.SetEnvironmentVariable("Tenancy__RestartOnMove", "false");
        Environment.SetEnvironmentVariable("Clusters__Key", ClustersKey);
        Environment.SetEnvironmentVariable("ConnectionStrings__openbao", OpenBao("leasecore", OpenBaoLeaseCoreSecret));

        _factory = new LeaseCoreFactory(Clock, SecurityLog);
        _factory.UseKestrel(_webPort);
        _factory.StartServer();

        // The platform, next to the API as in the AppHost. The API above keeps the tenants of its configuration (demo, neman,
        // lida); the platform's catalog starts empty, and PlatformTests add companies through it. Its realm and catalog are
        // its own, so the variables that differ are set for its build only.
        Environment.SetEnvironmentVariable("ConnectionStrings__platform", Database("leasecore_platform"));
        Environment.SetEnvironmentVariable("ConnectionStrings__openbao", OpenBao("platform", OpenBaoPlatformSecret));
        Environment.SetEnvironmentVariable("Auth__Authority", PlatformAuthority);
        Environment.SetEnvironmentVariable("Platform__Keycloak__Authority", Authority);
        Environment.SetEnvironmentVariable("Platform__Keycloak__ClientSecret", PlatformClientSecret);
        Environment.SetEnvironmentVariable("Web__Root", WebRoot("platform"));
        try
        {
            // Backups need Kubernetes; the test's cluster `shared` gets a stand-in that copies the database as it is now.
            var backups = new FakeClusterBackups(_postgres.GetConnectionString(), DateTimeOffset.UtcNow.AddHours(-1));
            // A subclass, not WithWebHostBuilder: the factory that one returns does not listen on the Kestrel port.
            _platform = new PlatformFactory(backups);
            _platform.UseKestrel(_platformWebPort);
            _platform.StartServer();
        }
        finally
        {
            Environment.SetEnvironmentVariable("ConnectionStrings__platform", null);
            Environment.SetEnvironmentVariable("ConnectionStrings__openbao", OpenBao("leasecore", OpenBaoLeaseCoreSecret));
            Environment.SetEnvironmentVariable("Auth__Authority", Authority);
            Environment.SetEnvironmentVariable("Web__Root", WebRoot());
        }
    }

    private const string OpenBaoPlatformSecret = "test-openbao-platform-secret";
    private const string OpenBaoLeaseCoreSecret = "test-openbao-leasecore-secret";

    /// <summary>The OpenBao of a process: its address and AppRole (<c>platform</c> writes, <c>leasecore</c> reads).</summary>
    public string OpenBao(string role, string secret) =>
        $"Endpoint=http://{_openbao.Hostname}:{_openbao.GetMappedPublicPort(8200)};RoleId={role};SecretId={secret}";

    /// <summary>The platform's OpenBao, for a test that reads a company's secret.</summary>
    public string PlatformOpenBao => OpenBao("platform", OpenBaoPlatformSecret);

    /// <summary>The key the registry seals the entered connection strings under, the platform's and the API's.</summary>
    public const string ClustersKey = "test-clusters-key-of-at-least-thirty-two-chars";

    /// <summary>The second database cluster, the target of the moves.</summary>
    public const string SecondCluster = "second";

    /// <summary>
    /// A database of a cluster as the platform's administrator connects to it, without the pool: the API's pool in this
    /// process has the same connection string, and a move closes its sessions.
    /// </summary>
    /// <summary>The storage of the files of the companies on <see cref="SecondCluster"/>.</summary>
    public string SecondStorage =>
        $"Endpoint=http://{_secondRustfs.Hostname}:{_secondRustfs.GetMappedPublicPort(9000)};AccessKey={StorageAccessKey};SecretKey={StorageSecretKey}";

    /// <summary>The Elasticsearch of the index of the companies on <see cref="SecondCluster"/>.</summary>
    public string SecondSearch => $"http://{_secondElasticsearch.Hostname}:{_secondElasticsearch.GetMappedPublicPort(9200)}";

    public string ClusterDatabase(string cluster, string database) =>
        new NpgsqlConnectionStringBuilder((cluster == SecondCluster ? _second : _postgres).GetConnectionString()) { Database = database, Pooling = false }.ConnectionString;

    /// <summary>The realm-management client of the platform in the realm <c>leasecore</c> (deploy/keycloak).</summary>
    public const string PlatformClientSecret = "leasecore-platform-dev-secret";

    /// <summary>The platform's API (docs/platform.md), in process.</summary>
    public WebApplicationFactory<PlatformDbContext> Platform => _platform ?? throw new InvalidOperationException("Fixture is not initialized.");

    /// <summary>The realm of the platform's administrators.</summary>
    public string PlatformAuthority => new Uri(new Uri(_keycloak.GetBaseAddress()), "realms/platform").ToString();

    /// <summary>A client of the platform's API as one of its administrators (deploy/keycloak/platform-realm.json).</summary>
    public async Task<HttpClient> CreatePlatformClientAsync(string userName = "platform.owner")
    {
        using var http = new HttpClient();
        using var response = await http.PostAsync(
            $"{PlatformAuthority}/protocol/openid-connect/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "password",
                ["client_id"] = "platform-web",
                ["username"] = userName,
                ["password"] = DevPassword,
                ["scope"] = "openid",
            }));
        response.EnsureSuccessStatusCode();
        var token = (await response.Content.ReadFromJsonAsync<TokenResponse>())!.AccessToken;
        var client = Platform.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>The tenant every test works in unless it names another: requests without a company in the host land here.</summary>
    public const string DemoTenant = "demo";

    /// <summary>The second company: in the realm the staff are its members, the product owner and the agent are not.</summary>
    public const string NemanTenant = "neman";

    /// <summary>
    /// The third company, of the tests of its status and plan (<c>TenantStatusTests</c>), which change them: no other
    /// test works in it. The administrator and the Minsk manager are its members.
    /// </summary>
    public const string LidaTenant = "lida";

    /// <summary>
    /// Makes <paramref name="tenantId"/> the tenant of the test's code that resolves the API's services directly (stores,
    /// the bus, jobs) until the scope is disposed, as a request or a message would.
    /// </summary>
    public IDisposable InTenant(string tenantId = DemoTenant)
    {
        var tenants = Factory.Services.GetRequiredService<CurrentTenant>();
        return tenants.Use(tenants.All.Single(t => t.Id == tenantId));
    }

    /// <summary>Mailpit's API (<c>/api/v1/messages</c>): the letters the API and Keycloak sent.</summary>
    public Uri MailpitAddress => new($"http://{_mailpit.Hostname}:{_mailpit.GetMappedPublicPort(8025)}/");

    /// <summary>The OpenFGA server: the tests read the tuples the API wrote.</summary>
    public Uri OpenFgaAddress => new($"http://{_openfga.Hostname}:{_openfga.GetMappedPublicPort(8080)}");

    /// <summary>The test broker as the API and the tests dial it.</summary>
    public string KafkaBootstrapServers => $"localhost:{_kafkaPort}";

    public string Authority => new Uri(new Uri(_keycloak.GetBaseAddress()), $"realms/{Realm}").ToString();

    /// <summary>Where the browser opens the app: the API serving the built SPA.</summary>
    public string WebAddress => $"http://localhost:{_webPort}";

    /// <summary>The platform's admin SPA (src/clients/platform/dist), served by the platform as in a single-host deployment.</summary>
    public string PlatformWebAddress => $"http://localhost:{_platformWebPort}";

    public async Task<HttpClient> CreateClientAsync(string? userName = null, string? tenantId = null)
    {
        var client = Factory.CreateClient();
        if (tenantId is not null)
        {
            client.DefaultRequestHeaders.Add(TenancySettings.HeaderName, tenantId);
        }

        if (userName is not null)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await GetAccessTokenAsync(userName));
        }

        return client;
    }

    public async Task<string> GetAccessTokenAsync(string userName)
    {
        using var http = new HttpClient();
        using var response = await http.PostAsync(
            $"{Authority}/protocol/openid-connect/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "password",
                ["client_id"] = "leasecore-web",
                ["username"] = userName,
                ["password"] = DevPassword,
                ["scope"] = "openid organization:*",
            }));

        response.EnsureSuccessStatusCode();
        var token = await response.Content.ReadFromJsonAsync<TokenResponse>();
        return token?.AccessToken ?? throw new InvalidOperationException("Keycloak returned no access token.");
    }

    /// <summary>
    /// Gives an account the API created (with a temporary password) the dev password for good, so a test signs in as it:
    /// the realm's admin client resets it through Keycloak's admin API.
    /// </summary>
    public async Task ActivateAccountAsync(string subject)
    {
        using var http = new HttpClient();
        using var token = await http.PostAsync(
            $"{Authority}/protocol/openid-connect/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = "leasecore-api-admin",
                ["client_secret"] = AdminClientSecret,
            }));
        token.EnsureSuccessStatusCode();
        var admin = (await token.Content.ReadFromJsonAsync<TokenResponse>())!.AccessToken;

        using var reset = new HttpRequestMessage(HttpMethod.Put, new Uri(new Uri(_keycloak.GetBaseAddress()), $"admin/realms/{Realm}/users/{subject}/reset-password"))
        {
            Content = JsonContent.Create(new { type = "password", value = DevPassword, temporary = false }),
        };
        reset.Headers.Authorization = new AuthenticationHeaderValue("Bearer", admin);
        (await http.SendAsync(reset)).EnsureSuccessStatusCode();
    }

    /// <summary>The platform's catalog, without the pool.</summary>
    public string PlatformDatabase => new NpgsqlConnectionStringBuilder(Database("leasecore_platform")) { Pooling = false }.ConnectionString;

    private string Database(string name) =>
        new NpgsqlConnectionStringBuilder(_postgres.GetConnectionString()) { Database = name }.ConnectionString;

    /// <summary>A database of `shared` through its pool of connections.</summary>
    private string Pooled(string database) =>
        $"Host={_pooler.Hostname};Port={_pooler.GetMappedPublicPort(5432)};Database={database};Username=postgres;Password=postgres;No Reset On Close=true";

    /// <summary>PgBouncer of the AppHost's pool of connections.</summary>
    public const string PoolerImage = "edoburu/pgbouncer:v1.26.1-p0";

    private async Task CreateDatabasesAsync(params string[] names)
    {
        await using var connection = new NpgsqlConnection(_postgres.GetConnectionString());
        await connection.OpenAsync();
        foreach (var name in names)
        {
            await using var command = new NpgsqlCommand($"create database {name}", connection);
            await command.ExecuteNonQueryAsync();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_platform is not null)
        {
            await _platform.DisposeAsync();
        }

        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }

        await _keycloak.DisposeAsync();
        await _rustfs.DisposeAsync();
        await _elasticsearch.DisposeAsync();
        await _secondRustfs.DisposeAsync();
        await _secondElasticsearch.DisposeAsync();
        await _gotenberg.DisposeAsync();
        await _kafka.DisposeAsync();
        await _mailpit.DisposeAsync();
        await _openfga.DisposeAsync();
        await _postgres.DisposeAsync();
        await _second.DisposeAsync();
        await _pooler.DisposeAsync();
        await _openbao.DisposeAsync();
        await _network.DisposeAsync();
    }

    /// <summary>
    /// A free port below the kernel's ephemeral range (32768–60999 on Linux). Port 0 would hand out one from that range,
    /// and Docker maps the containers started after the pick to the same range: one of them took the API's port in CI.
    /// </summary>
    private static int FreePort()
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            var port = Random.Shared.Next(20_000, 32_000);
            try
            {
                using var listener = new TcpListener(IPAddress.Loopback, port);
                listener.Start();
                return port;
            }
            catch (SocketException)
            {
            }
        }

        throw new InvalidOperationException("No free port between 20000 and 32000.");
    }

    /// <summary>The repository realm plus this run's SPA origin among the web client's redirect URIs.</summary>
    private static byte[] RealmWithRedirect(string webAddress)
    {
        var realm = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "keycloak", "leasecore-realm.json")))!;
        var client = realm["clients"]!.AsArray().Single(c => (string?)c!["clientId"] == "leasecore-web")!;
        client["redirectUris"]!.AsArray().Add($"{webAddress}/*");
        realm["organizations"]!.AsArray().Add(new JsonObject
        {
            ["name"] = "Лида Лизинг",
            ["alias"] = LidaTenant,
            ["enabled"] = true,
            ["domains"] = new JsonArray(new JsonObject { ["name"] = "lida.leasecore.by", ["verified"] = false }),
            ["members"] = new JsonArray(
                new JsonObject { ["username"] = "hq.admin", ["membershipType"] = "UNMANAGED" },
                new JsonObject { ["username"] = "minsk1.manager", ["membershipType"] = "UNMANAGED" }),
        });
        return System.Text.Encoding.UTF8.GetBytes(realm.ToJsonString());
    }

    /// <summary>The repository's realm of the platform plus this run's admin SPA origin among its client's redirect URIs.</summary>
    private static byte[] PlatformRealmWithRedirect(string webAddress)
    {
        var realm = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "keycloak", "platform-realm.json")))!;
        var client = realm["clients"]!.AsArray().Single(c => (string?)c!["clientId"] == "platform-web")!;
        client["redirectUris"]!.AsArray().Add($"{webAddress}/*");
        return System.Text.Encoding.UTF8.GetBytes(realm.ToJsonString());
    }

    /// <summary>The checkout the tests run from: the directory of LeaseCore.slnx above the test output.</summary>
    public static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LeaseCore.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("LeaseCore.slnx not found above the test output.");
    }

    /// <summary>src/clients/web/dist, built with <c>pnpm build</c> in src/clients before the tests (CI does it too).</summary>
    private static string WebRoot(string client = "web")
    {
        var root = Path.Combine(RepositoryRoot(), "src", "clients", client, "dist");
        return File.Exists(Path.Combine(root, "index.html"))
            ? root
            : throw new InvalidOperationException($"The SPA is not built: {root}/index.html is missing. Run `pnpm install && pnpm build` in src/clients first.");
    }

    private sealed class LeaseCoreFactory(TestClock clock, LogSink log) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            builder.ConfigureLogging(logging => logging.AddProvider(log)).ConfigureTestServices(services =>
            {
                services.AddSingleton<TimeProvider>(clock);
                services.AddSingleton<IEgrRegistry, FakeEgrRegistry>();

                // Keycloak issues tokens on real time: the moved clock must not expire them.
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, o => o.TimeProvider = TimeProvider.System);
            });
    }

    private sealed class PlatformFactory(FakeClusterBackups backups) : WebApplicationFactory<PlatformDbContext>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            builder.ConfigureTestServices(services => services.AddSingleton<platform::LeaseCore.Platform.Api.Backups.IClusterBackups>(backups));
    }

    private sealed record TokenResponse([property: JsonPropertyName("access_token")] string AccessToken);
}
