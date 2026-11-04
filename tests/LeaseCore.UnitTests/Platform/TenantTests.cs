using LeaseCore.Platform.Api.Domain;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Tenancy;

namespace LeaseCore.UnitTests.Platform;

/// <summary>A company of the platform's catalog: its functions, its plan and its statuses (docs/platform.md).</summary>
public sealed class TenantTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 8, 12, 0, 0, TimeSpan.Zero);

    private static readonly Dictionary<string, Plan> Plans = FeatureCatalog.DefaultPlans().ToDictionary(p => p.Code);

    private static Tenant Working(string plan)
    {
        var tenant = Tenant.Register("brest", "Брест Лизинг", Plans[plan], new("admin@brest.by", "Ковалёв", "Игорь"), Now, "tenants.manager");
        tenant.Prepared(Plans[plan], Now, new DateOnly(2026, 10, 8));
        return tenant;
    }

    [Fact]
    public void The_functions_are_the_plan_with_the_bought_and_given_ones_without_the_taken_away()
    {
        var start = Plans["start"];
        TenantExtra Extra(string feature, ExtraKind kind) => new(feature, kind, null, null, Now, "finance.officer");

        Assert.Equal([Features.Informing], Tenant.Effective(start, []));
        Assert.Equal(
            [Features.OrgStructure, Features.Branding],
            Tenant.Effective(start, [Extra(Features.OrgStructure, ExtraKind.AddOn), Extra(Features.Branding, ExtraKind.Grant), Extra(Features.Informing, ExtraKind.Revoke)]));
    }

    [Fact]
    public void A_prepared_company_starts_its_trial_of_fourteen_days()
    {
        var tenant = Working("start");

        Assert.Equal(TenantStatus.Trial, tenant.Status);
        Assert.Equal(new DateOnly(2026, 10, 22), tenant.TrialEndsOn);
        Assert.Equal(0, tenant.MonthlyAmount(Plans["start"]));
    }

    [Fact]
    public void A_bought_function_is_paid_for_and_ends_with_a_plan_that_includes_it()
    {
        var tenant = Working("start");
        tenant.Move(TenantStatus.Active, null, Now, "finance.officer");
        tenant.AddExtra(Plans["start"], Features.OrgStructure, ExtraKind.AddOn, null, Now, "finance.officer");

        Assert.Equal(690 + 190, tenant.MonthlyAmount(Plans["start"]));

        tenant.ChangePlan(Plans["business"]);

        Assert.Empty(tenant.Extras);
        Assert.Equal(2490, tenant.MonthlyAmount(Plans["business"]));
        Assert.Contains(Features.OrgStructure, tenant.Features);
    }

    [Fact]
    public void A_function_the_plan_does_not_sell_is_not_bought()
    {
        var tenant = Working("start");

        Assert.Throws<DomainException>(() => tenant.AddExtra(Plans["start"], Features.ClientPortal, ExtraKind.AddOn, null, Now, "finance.officer"));
        Assert.Throws<DomainException>(() => tenant.AddExtra(Plans["start"], Features.ClientPortal, ExtraKind.Grant, null, Now, "finance.officer"));
    }

    [Theory]
    [InlineData(TenantStatus.Trial, TenantStatus.Active, true)]
    [InlineData(TenantStatus.Suspended, TenantStatus.Active, true)]
    [InlineData(TenantStatus.Disabled, TenantStatus.Deleted, true)]
    [InlineData(TenantStatus.Active, TenantStatus.Deleted, false)]
    [InlineData(TenantStatus.Active, TenantStatus.Trial, false)]
    [InlineData(TenantStatus.Deleted, TenantStatus.Active, false)]
    public void The_lifecycle_says_which_status_follows_which(TenantStatus from, TenantStatus to, bool allowed) =>
        Assert.Equal(allowed, TenantLifecycle.Allows(from, to));

    [Fact]
    public void A_closed_company_keeps_its_data_ninety_days_and_a_suspension_needs_a_reason()
    {
        var tenant = Working("business");

        Assert.Throws<DomainException>(() => tenant.Move(TenantStatus.Suspended, " ", Now, "finance.officer"));
        tenant.Move(TenantStatus.Disabled, "Договор расторгнут", Now, "platform.owner", new DateOnly(2026, 10, 8));

        Assert.Equal(new DateOnly(2027, 1, 6), tenant.DataKeptUntil);
        Assert.Equal("Договор расторгнут", tenant.ToRecord().Reason);
        Assert.Equal("Disabled", tenant.ToRecord().Status);
    }

    [Fact]
    public void A_deleted_company_keeps_its_name_and_forgets_its_administrator()
    {
        var tenant = Working("start");
        Assert.Throws<DomainException>(tenant.Forget);
        tenant.Move(TenantStatus.Disabled, "Договор расторгнут", Now, "platform.owner", new DateOnly(2026, 10, 8));
        tenant.Move(TenantStatus.Deleted, "Срок хранения данных истёк", Now, "platform");

        tenant.Forget();

        Assert.Equal("Брест Лизинг", tenant.Name);
        Assert.Equal(string.Empty, tenant.AdminEmail);
        Assert.Equal(string.Empty, tenant.AdminLastName);
        Assert.Null(tenant.AdminMiddleName);
    }
}
