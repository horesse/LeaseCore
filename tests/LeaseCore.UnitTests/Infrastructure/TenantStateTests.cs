using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.Platform.Contracts;
using LeaseCore.SharedKernel.Tenancy;
using Microsoft.Extensions.Configuration;

namespace LeaseCore.UnitTests.Infrastructure;

/// <summary>The table «статус → экран → код» of the design: what an API request meets in each status of the company.</summary>
public sealed class TenantStateTests
{
    [Theory]
    [InlineData(TenantStatus.Provisioning, "GET", 503, "TENANT_PROVISIONING")]
    [InlineData(TenantStatus.Provisioning, "POST", 503, "TENANT_PROVISIONING")]
    [InlineData(TenantStatus.Trial, "POST", null, null)]
    [InlineData(TenantStatus.Active, "DELETE", null, null)]
    [InlineData(TenantStatus.Grace, "PUT", null, null)]
    [InlineData(TenantStatus.Suspended, "GET", null, null)]
    [InlineData(TenantStatus.Suspended, "HEAD", null, null)]
    [InlineData(TenantStatus.Suspended, "POST", 423, "TENANT_READ_ONLY")]
    [InlineData(TenantStatus.Suspended, "PATCH", 423, "TENANT_READ_ONLY")]
    [InlineData(TenantStatus.Disabled, "GET", 403, "TENANT_DISABLED")]
    public void A_request_meets_the_answer_of_the_status(TenantStatus status, string method, int? code, string? problem)
    {
        var refusal = new TenantState(status).Refuses(method);

        Assert.Equal(code, refusal?.Status);
        Assert.Equal(problem, refusal?.Code);
    }

    [Theory]
    [InlineData("GET", null)]
    [InlineData("POST", 423)]
    [InlineData("DELETE", 423)]
    public void A_company_in_maintenance_reads_and_refuses_writes(string method, int? code)
    {
        var state = new TenantState(TenantStatus.Active, Maintenance: "Переносим базу");

        var refusal = state.Refuses(method);

        Assert.Equal(code, refusal?.Status);
        Assert.Equal(code is null ? null : "TENANT_MAINTENANCE", refusal?.Code);
        Assert.True(state.ReadOnly);
        Assert.False(state.Works);
    }

    [Fact]
    public void Only_trial_active_and_grace_run_jobs_and_letters()
    {
        var working = Enum.GetValues<TenantStatus>().Where(s => new TenantState(s).Works);

        Assert.Equal([TenantStatus.Trial, TenantStatus.Active, TenantStatus.Grace], working);
    }

    [Fact]
    public void The_configuration_gives_the_status_and_the_plan()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:tenant-demo"] = "Host=db",
            ["ConnectionStrings:tenant-neman"] = "Host=db",
            ["Tenancy:Tenants:0:Id"] = "demo",
            ["Tenancy:Tenants:1:Id"] = "neman",
            ["Tenancy:Tenants:1:Status"] = "suspended",
            ["Tenancy:Tenants:1:Reason"] = "Счёт за сентябрь не оплачен",
            ["Tenancy:Tenants:1:Features"] = "informing, branding",
        }).Build();

        var catalog = TenantCatalog.From(configuration);
        var demo = catalog.StateOf(catalog.Find("demo")!);
        var neman = catalog.StateOf(catalog.Find("neman")!);

        Assert.Equal(TenantState.Working, demo);
        Assert.Equal(Features.All, demo.EnabledFeatures);
        Assert.Equal(TenantStatus.Suspended, neman.Status);
        Assert.Equal("Счёт за сентябрь не оплачен", neman.Reason);
        Assert.Equal([Features.Informing, Features.Branding], neman.EnabledFeatures);
        Assert.False(catalog.Allows("neman", Features.Informing));
        Assert.True(catalog.Allows("demo", Features.Informing));
    }

    [Fact]
    public void An_unknown_function_in_the_plan_stops_the_start()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:tenant-demo"] = "Host=db",
            ["Tenancy:Tenants:0:Id"] = "demo",
            ["Tenancy:Tenants:0:Features:0"] = "org-structur",
        }).Build();

        var error = Assert.Throws<InvalidOperationException>(() => TenantCatalog.From(configuration));

        Assert.Contains("org-structur", error.Message, StringComparison.Ordinal);
    }
}

/// <summary>A job's occurrence runs for the working companies whose plan includes its function.</summary>
public sealed class RecurringJobTenantsTests
{
    [Fact]
    public void A_job_skips_companies_that_do_not_work_or_lack_its_function()
    {
        var tenants = new[] { "demo", "neman", "lida", "brest" }.Select(id => new LeaseCoreTenant
        {
            Id = id,
            Identifier = id,
            Name = id,
            ConnectionString = "Host=db",
            Bucket = id,
        });
        var catalog = new TenantCatalog(tenants, new Dictionary<string, TenantState>
        {
            ["neman"] = new(TenantStatus.Suspended),
            ["lida"] = new(TenantStatus.Grace, Features: new HashSet<string>()),
            ["brest"] = new(TenantStatus.Provisioning),
        });

        var ledger = new LeaseCore.Infrastructure.Jobs.RecurringJob("billing-ledger", typeof(object), "0 * * * *");
        var letters = ledger with { Name = "informing-letters", Feature = Features.Informing };

        Assert.Equal(["demo", "lida"], ledger.RunsFor(catalog).Select(t => t.Id));
        Assert.Equal(["demo"], letters.RunsFor(catalog).Select(t => t.Id));
    }
}

/// <summary>The platform's events change the catalog of a running API (docs/platform.md).</summary>
public sealed class TenantCatalogChangeTests
{
    private static readonly IConfiguration Cluster = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["ConnectionStrings:cluster-shared"] = "Host=db;Username=leasecore;Password=secret",
    }).Build();

    private static TenantRecord Record(string id, string status = "Provisioning", params string[] features) => new(
        id, $"Лизинг {id}", status, null, DateTimeOffset.UnixEpoch, null, features, "shared", $"leasecore_{id}", $"lc-{id}");

    [Fact]
    public void A_company_of_the_platform_lives_in_its_database_on_the_cluster()
    {
        var tenant = TenantCatalog.TenantOf(Record("brest"), Cluster);

        Assert.Equal("Host=db;Username=leasecore;Password=secret;Database=leasecore_brest", tenant.ConnectionString);
        Assert.Equal("lc-brest", tenant.Bucket);
        Assert.False(tenant.Demo);
    }

    [Fact]
    public void A_new_company_joins_the_catalog_once_and_its_changes_follow()
    {
        var catalog = new TenantCatalog([], allowEmpty: true);
        var brest = TenantCatalog.TenantOf(Record("brest"), Cluster);

        Assert.True(catalog.Add(brest, TenantCatalog.StateOf(Record("brest"))));
        Assert.False(catalog.Add(brest, TenantState.Working));
        Assert.Equal(TenantStatus.Provisioning, catalog.StateOf(brest).Status);

        catalog.Update("brest", "Брест Лизинг", TenantCatalog.StateOf(Record("brest", "Trial", Features.Informing)));

        var renamed = catalog.Find("brest")!;
        Assert.Equal("Брест Лизинг", renamed.Name);
        Assert.Equal(brest.ConnectionString, renamed.ConnectionString);
        Assert.Equal(["Брест Лизинг"], catalog.All.Select(t => t.Name));
        Assert.True(catalog.Allows("brest", Features.Informing));
        Assert.False(catalog.Allows("brest", Features.OrgStructure));
    }

    [Fact]
    public void A_company_on_a_cluster_with_a_pool_connects_through_it_without_resetting_the_session()
    {
        var pooled = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:cluster-shared"] = "Host=db;Username=leasecore;Password=secret",
            ["ConnectionStrings:cluster-shared-pooler"] = "pooler:6432",
        }).Build();

        var tenant = TenantCatalog.TenantOf(Record("brest"), pooled);

        Assert.Equal("Host=pooler;Username=leasecore;Password=secret;Database=leasecore_brest;Port=6432;No Reset On Close=True", tenant.ConnectionString);
    }

    [Theory]
    [InlineData("pooler:6432", "pooler", 6432)]
    [InlineData("Host=postgres-pooler-service;Port=5432;Username=postgres", "postgres-pooler-service", 5432)]
    [InlineData("Host=pooler", "pooler", 5432)]
    [InlineData("pooler", "pooler", 5432)]
    public void The_pool_s_address_is_a_host_and_port_or_a_connection_string(string value, string host, int port) =>
        Assert.Equal((host, port), TenantCatalog.PoolerAddress(value));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("pooler:0")]
    [InlineData("pooler:port")]
    [InlineData(":5432")]
    [InlineData("pooler:70000")]
    public void Without_a_host_and_a_port_there_is_no_pool(string? value) => Assert.Null(TenantCatalog.PoolerAddress(value));

    [Fact]
    public void A_status_this_version_does_not_know_is_refused()
    {
        var error = Assert.Throws<InvalidOperationException>(() => TenantCatalog.StateOf(Record("brest", "Frozen")));

        Assert.Contains("Frozen", error.Message, StringComparison.Ordinal);
    }
}
