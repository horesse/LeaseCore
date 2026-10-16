using LeaseCore.Platform.Api.Domain;
using LeaseCore.Platform.Contracts;
using LeaseCore.SharedKernel.Errors;
using PlatformBilling = LeaseCore.Platform.Api.Domain.Billing;

namespace LeaseCore.UnitTests.Platform;

/// <summary>The plan constructor and the additions to a company's limits (docs/platform.md, «Конструктор тарифов», «Квоты»).</summary>
public sealed class QuotaExtraTests
{
    private const long Gigabyte = 1L << 30;

    private static readonly DateTimeOffset Now = new(2026, 10, 16, 12, 0, 0, TimeSpan.Zero);

    private static Dictionary<string, Plan> Plans() => FeatureCatalog.DefaultPlans().ToDictionary(p => p.Code);

    private static Tenant Paying(Plan plan)
    {
        var tenant = Tenant.Register("brest", "Брест Лизинг", plan, new("admin@brest.by", "Ковалёв", "Игорь"), Now, "tenants.manager");
        tenant.Prepared(plan, Now, new DateOnly(2026, 10, 1));
        Assert.True(tenant.TrialEnds(new DateOnly(2026, 10, 15), Now));
        return tenant;
    }

    [Fact]
    public void An_addition_raises_the_limit_LeaseCore_reads_and_the_monthly_amount()
    {
        var plan = Plans()["start"];
        var tenant = Paying(plan);
        var storage = plan.Quota(QuotaResources.Storage)!.Limit;

        tenant.SetQuotaExtra(plan, QuotaResources.Storage, 10 * Gigabyte, 45m, null, Now, "finance.officer");

        Assert.Contains(new TenantQuota(QuotaResources.Storage, storage + 10 * Gigabyte, QuotaKinds.Hard), tenant.ToRecord().Quotas!);
        Assert.Equal(plan.MonthlyPrice + 45m, tenant.MonthlyAmount(plan));
        var line = Assert.Single(PlatformBilling.Lines(plan, tenant.Extras, tenant.QuotaExtras, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 1), [], null),
            l => l.Text.StartsWith("Добавка", StringComparison.Ordinal));
        Assert.Equal("Добавка «Хранилище файлов» +10 ГБ, ноябрь 2026", line.Text);
        Assert.Equal(45m, line.Amount);

        tenant.RemoveQuotaExtra(plan, QuotaResources.Storage);
        Assert.Contains(new TenantQuota(QuotaResources.Storage, storage, QuotaKinds.Hard), tenant.ToRecord().Quotas!);
        Assert.Equal(plan.MonthlyPrice, tenant.MonthlyAmount(plan));
    }

    [Fact]
    public void A_free_addition_is_an_exception_with_a_reason_and_never_a_line_of_the_invoice()
    {
        var plan = Plans()["start"];
        var tenant = Paying(plan);

        Assert.Throws<DomainException>(() => tenant.SetQuotaExtra(plan, QuotaResources.Users, 5, null, null, Now, "finance.officer"));
        tenant.SetQuotaExtra(plan, QuotaResources.Users, 5, null, "пилот до конца года", Now, "finance.officer");

        Assert.Equal(plan.MonthlyPrice, tenant.MonthlyAmount(plan));
        Assert.DoesNotContain(
            PlatformBilling.Lines(plan, tenant.Extras, tenant.QuotaExtras, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 1), [], null),
            l => l.Text.StartsWith("Добавка", StringComparison.Ordinal));
    }

    [Fact]
    public void An_overage_is_counted_over_the_raised_limit()
    {
        var plan = Plans()["business"];
        var tenant = Paying(plan);
        var emails = plan.Quota(QuotaResources.Emails)!;
        Assert.Equal(QuotaKinds.Overage, emails.Kind);
        var october = TenantUsage.Of(tenant.Id, new DateOnly(2026, 10, 1));
        october.Measured(Now, new Dictionary<string, long> { [QuotaResources.Emails] = emails.Limit + 300 });

        tenant.SetQuotaExtra(plan, QuotaResources.Emails, 200, 10m, null, Now, "finance.officer");
        var overage = Assert.Single(
            PlatformBilling.Lines(plan, tenant.Extras, tenant.QuotaExtras, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 1), [], october),
            l => l.Text.StartsWith("Перерасход", StringComparison.Ordinal));

        Assert.Equal(PlatformBilling.Round(100 * emails.OveragePrice!.Value), overage.Amount);
    }

    [Fact]
    public void A_limit_the_plan_does_not_have_takes_no_addition_and_a_new_plan_drops_the_ones_it_cannot_carry()
    {
        var plans = Plans();
        var plan = plans["start"];
        var tenant = Paying(plan);
        plan.SetQuota(QuotaResources.ApiCalls, null, QuotaKinds.Rate, null);

        Assert.Throws<DomainException>(() => tenant.SetQuotaExtra(plan, QuotaResources.ApiCalls, 1000, 5m, null, Now, "finance.officer"));
        Assert.Throws<DomainException>(() => tenant.SetQuotaExtra(plan, QuotaResources.Users, 0, 5m, null, Now, "finance.officer"));

        tenant.SetQuotaExtra(plan, QuotaResources.Users, 5, 20m, null, Now, "finance.officer");
        var business = plans["business"];
        business.SetQuota(QuotaResources.Users, null, QuotaKinds.Hard, null);
        tenant.ChangePlan(business);

        Assert.Empty(tenant.QuotaExtras);
    }

    [Fact]
    public void A_designed_plan_copies_the_offer_and_limits_of_its_source_and_an_archived_one_is_not_on_sale()
    {
        var plans = Plans();
        var source = plans["business"];

        var plan = Plan.Design("business-plus", "Бизнес плюс", 3200, false, 9, source);

        Assert.Equal(source.Quotas, plan.Quotas);
        Assert.Equal(source.Features, plan.Features);
        Assert.Equal(source.GraceDays, plan.GraceDays);
        Assert.False(plan.Trial);
        Assert.Empty(Plan.Design("empty", "Пустой", 0, false, 10, null).Quotas);

        plan.Archive(true);
        Assert.Throws<DomainException>(plan.EnsureOnSale);
        plan.Archive(false);
        plan.EnsureOnSale();
        Assert.Throws<DomainException>(() => plans["trial"].Archive(true));
    }
}
