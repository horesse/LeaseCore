using CsCheck;
using LeaseCore.Platform.Api.Domain;
using LeaseCore.Platform.Contracts;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Tenancy;
using PlatformBilling = LeaseCore.Platform.Api.Domain.Billing;

namespace LeaseCore.UnitTests.Platform;

/// <summary>The arithmetic of the platform's billing and how it moves a company (docs/platform.md, «Биллинг»).</summary>
public sealed class BillingTests
{
    private static readonly DateTimeOffset Now = new(2026, 10, 8, 12, 0, 0, TimeSpan.Zero);

    private static readonly Dictionary<string, Plan> Plans = FeatureCatalog.DefaultPlans().ToDictionary(p => p.Code);

    private static Tenant Paying(string plan)
    {
        var tenant = Tenant.Register("brest", "Брест Лизинг", Plans[plan], new("admin@brest.by", "Ковалёв", "Игорь"), Now, "tenants.manager");
        tenant.Prepared(Plans[plan], Now, new DateOnly(2026, 10, 8));
        Assert.True(tenant.TrialEnds(new DateOnly(2026, 10, 22), Now));
        return tenant;
    }

    [Fact]
    public void The_surcharge_of_a_dearer_plan_is_its_difference_for_the_rest_of_the_month()
    {
        // W1 of the canvas: Старт → Бизнес from the 9th of October, 23 days of 31.
        Assert.Equal(1335.48m, PlatformBilling.Surcharge(690, 2490, new DateOnly(2026, 10, 9)));
        Assert.Equal(1800m, PlatformBilling.Surcharge(690, 2490, new DateOnly(2026, 10, 1)));
        Assert.Equal(0m, PlatformBilling.Surcharge(2490, 690, new DateOnly(2026, 10, 9)));
    }

    [Fact]
    public void A_prorated_price_never_passes_the_monthly_one_and_the_last_day_costs_one_day()
    {
        Gen.Select(Gen.Long[0, 10_000_000].Select(cents => cents / 100m), Gen.Date[new DateTime(2024, 1, 1), new DateTime(2030, 12, 31)])
            .Sample((monthly, date) =>
            {
                var from = DateOnly.FromDateTime(date);
                var prorated = PlatformBilling.Prorate(monthly, from);
                var days = DateTime.DaysInMonth(from.Year, from.Month);
                Assert.InRange(prorated, 0, monthly);
                Assert.Equal(Math.Round(prorated, 2), prorated);
                Assert.Equal(monthly, PlatformBilling.Prorate(monthly, new DateOnly(from.Year, from.Month, 1)));
                Assert.Equal(PlatformBilling.Round(monthly / days), PlatformBilling.Prorate(monthly, PlatformBilling.EndOfMonth(from)));
            });
    }

    [Fact]
    public void The_VAT_of_twenty_percent_is_added_to_the_net_once()
    {
        var (net, vat, total) = PlatformBilling.Totals([new("Тариф «Старт», октябрь 2026", 690), new("Перерасход", 18)]);

        Assert.Equal(708m, net);
        Assert.Equal(141.60m, vat);
        Assert.Equal(849.60m, total);
    }

    [Fact]
    public void An_overage_counts_every_started_unit_over_the_limit_at_its_price()
    {
        var emails = Plans["start"].Quota(QuotaResources.Emails)!;

        Assert.Equal(QuotaKinds.Overage, emails.Kind);
        Assert.Equal(0m, PlatformBilling.Overage(emails, 2_000));
        Assert.Equal(0.05m, PlatformBilling.Overage(emails, 2_001));
        Assert.Equal(18m, PlatformBilling.Overage(emails, 2_360));

        // A hard limit is never billed: it refuses instead.
        Assert.Equal(0m, PlatformBilling.Overage(Plans["start"].Quota(QuotaResources.Users)!, 50));
        Assert.Equal(2, PlatformBilling.Over(FeatureCatalog.Gigabyte + 1, 0, FeatureCatalog.Gigabyte));
    }

    [Fact]
    public void A_warning_comes_once_when_a_quota_reaches_eighty_ninety_five_and_a_hundred_percent()
    {
        Assert.Null(PlatformBilling.Crossed(null, 79, 100));
        Assert.Equal(80, PlatformBilling.Crossed(null, 80, 100));
        Assert.Null(PlatformBilling.Crossed(81, 90, 100));
        Assert.Equal(95, PlatformBilling.Crossed(81, 96, 100));
        Assert.Equal(100, PlatformBilling.Crossed(10, 120, 100));
        Assert.Null(PlatformBilling.Crossed(120, 130, 100));
    }

    [Fact]
    public void A_soft_limit_allows_ten_percent_more_an_overage_never_refuses()
    {
        Assert.Equal(330, QuotaKinds.Ceiling(QuotaKinds.Soft, 300));
        Assert.Equal(10, QuotaKinds.Ceiling(QuotaKinds.Hard, 10));
        Assert.Null(QuotaKinds.Ceiling(QuotaKinds.Overage, 2_000));
    }

    [Fact]
    public void The_first_invoice_after_the_trial_is_for_the_rest_of_the_month_with_the_bought_functions()
    {
        var tenant = Paying("start");
        tenant.AddExtra(Plans["start"], Features.OrgStructure, ExtraKind.AddOn, null, Now, "finance.officer");

        var lines = PlatformBilling.Lines(Plans["start"], tenant.Extras, tenant.QuotaExtras, new DateOnly(2026, 10, 1), tenant.PayingSince!.Value, [], null);

        Assert.Equal(new DateOnly(2026, 10, 22), tenant.PayingSince);
        Assert.Equal(["Тариф «Старт», 22.10–31.10.2026", "Функция «Оргструктура», 22.10–31.10.2026"], lines.Select(l => l.Text));
        Assert.Equal([PlatformBilling.Prorate(690, new DateOnly(2026, 10, 22)), PlatformBilling.Prorate(190, new DateOnly(2026, 10, 22))], lines.Select(l => l.Amount));
    }

    [Fact]
    public void A_monthly_invoice_has_the_plan_the_charges_and_the_overage_of_the_month_before()
    {
        var tenant = Paying("start");
        var correction = Charge.Create(tenant.Id, ChargeKind.Correction, "Скидка за простой", -100, Now, "finance.officer");
        var september = TenantUsage.Of(tenant.Id, new DateOnly(2026, 9, 1));
        september.Measured(Now, new Dictionary<string, long> { [QuotaResources.Emails] = 2_360, [QuotaResources.Prints] = 900 });

        var lines = PlatformBilling.Lines(Plans["start"], tenant.Extras, tenant.QuotaExtras, new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 1), [correction], september);

        Assert.Equal(["Тариф «Старт», октябрь 2026", "Скидка за простой", "Перерасход «Письма в месяц» за сентябрь 2026: 360 × 0,05"], lines.Select(l => l.Text));
        Assert.Equal([690m, -100m, 18m], lines.Select(l => l.Amount));
    }

    [Fact]
    public void An_overdue_invoice_moves_the_company_to_the_grace_period_then_suspends_it_and_its_payment_lets_it_work()
    {
        var tenant = Paying("start");
        var invoice = new UnpaidInvoice("СЧ-2026-0398", 828, new DateOnly(2026, 11, 11));

        Assert.True(tenant.HoldFor(invoice, TenantStatus.Grace, "Счёт не оплачен", Now, new DateOnly(2026, 11, 12)));
        Assert.False(tenant.HoldFor(invoice, TenantStatus.Grace, "Счёт не оплачен", Now, new DateOnly(2026, 11, 13)));
        Assert.Equal(invoice, tenant.ToRecord().UnpaidInvoice);
        Assert.True(tenant.HoldFor(invoice, TenantStatus.Suspended, "Не оплачен счёт", Now, new DateOnly(2026, 11, 26)));
        Assert.Equal(TenantStatus.Suspended, tenant.Status);

        Assert.False(tenant.Paid("СЧ-2026-0400", null, Now, "finance.officer"));
        Assert.True(tenant.Paid(invoice.Number, null, Now, "finance.officer"));
        Assert.Equal(TenantStatus.Active, tenant.Status);
        Assert.Null(tenant.Hold);
        Assert.Null(tenant.ToRecord().UnpaidInvoice);
    }

    [Fact]
    public void A_company_an_administrator_let_work_is_not_held_again_for_the_same_invoice()
    {
        var tenant = Paying("start");
        var invoice = new UnpaidInvoice("СЧ-2026-0398", 828, new DateOnly(2026, 11, 11));
        tenant.HoldFor(invoice, TenantStatus.Grace, null, Now, new DateOnly(2026, 11, 12));
        tenant.Move(TenantStatus.Active, null, Now, "tenants.manager");

        Assert.False(tenant.HoldFor(invoice, TenantStatus.Grace, null, Now, new DateOnly(2026, 11, 13)));
        Assert.True(tenant.HoldFor(invoice with { Number = "СЧ-2026-0420" }, TenantStatus.Grace, null, Now, new DateOnly(2026, 12, 12)));
    }

    [Fact]
    public void A_paid_or_void_invoice_does_not_change()
    {
        var invoice = Invoice.Issue("СЧ-2026-0001", "brest", new DateOnly(2026, 10, 1), [new("Тариф", 690)], new DateOnly(2026, 10, 1), null);

        Assert.Equal(new DateOnly(2026, 10, 11), invoice.DueOn);
        Assert.False(invoice.OverdueOn(new DateOnly(2026, 10, 11)));
        Assert.True(invoice.OverdueOn(new DateOnly(2026, 10, 12)));
        Assert.Throws<DomainException>(() => invoice.Pay(new DateOnly(2026, 9, 30), null, "finance.officer"));
        invoice.Pay(new DateOnly(2026, 10, 2), "п/п 15", "finance.officer");
        Assert.Throws<DomainException>(() => invoice.Pay(new DateOnly(2026, 10, 2), null, "finance.officer"));
        Assert.Throws<DomainException>(() => invoice.Cancel("ошибка", "finance.officer"));
        Assert.False(invoice.OverdueOn(new DateOnly(2026, 12, 1)));
    }

    [Fact]
    public void A_plan_rejects_an_overage_without_a_price_and_a_resource_it_does_not_know()
    {
        var plan = Plans["business"];

        Assert.Throws<DomainException>(() => plan.SetQuota(QuotaResources.Emails, 100, QuotaKinds.Overage, null));
        Assert.Throws<DomainException>(() => plan.SetQuota("rockets", 1, QuotaKinds.Hard, null));
        plan.SetQuota(QuotaResources.ApiCalls, null, QuotaKinds.Rate, null);
        Assert.Null(plan.Quota(QuotaResources.ApiCalls));
    }

    [Fact]
    public void A_company_carries_its_plans_name_and_limits_to_LeaseCore()
    {
        var tenant = Paying("start");
        tenant.ChangePlan(Plans["business"]);

        var record = tenant.ToRecord();
        Assert.Equal("Бизнес", record.Plan);
        Assert.Contains(new TenantQuota(QuotaResources.Users, 50, QuotaKinds.Hard), record.Quotas!);
    }
}
