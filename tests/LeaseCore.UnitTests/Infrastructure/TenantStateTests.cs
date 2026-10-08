using LeaseCore.Infrastructure.Tenancy;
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
            Id = id, Identifier = id, Name = id, ConnectionString = "Host=db", Bucket = id,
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
