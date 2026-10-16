using LeaseCore.Platform.Contracts;
using LeaseCore.SharedKernel.Tenancy;

namespace LeaseCore.Platform.Api.Domain;

/// <summary>A paid function as the platform's screens name it.</summary>
public sealed record FeatureInfo(string Code, string Name, string Description);

/// <summary>
/// The paid functions of LeaseCore (<see cref="Features"/>) in words, and the plans the platform starts with: the table
/// «Фича-флаги и платные функции» of the architecture. The plans are seeded once; then the B2 editor owns them.
/// </summary>
public static class FeatureCatalog
{
    public static IReadOnlyList<FeatureInfo> All { get; } =
    [
        new(Features.OrgStructure, "Оргструктура", "Создание и перенос подразделений. Без функции компания работает в тех, что есть."),
        new(Features.Informing, "Информирование", "Письма клиентам по событиям договора, подписки и шаблоны."),
        new(Features.ClientPortal, "Кабинет клиента", "Клиенты видят свои договоры, график и платежи."),
        new(Features.PartnerPortal, "Кабинет партнёра", "Агенты и поставщики подают заявления и видят свои сделки."),
        new(Features.OpenApi, "Открытый API", "Доступ к API LeaseCore для систем компании."),
        new(Features.Branding, "Свой бренд", "Логотип, цвета и адрес компании в интерфейсе и письмах."),
        new(Features.Analytics, "Аналитика", "Отчёты и витрины по портфелю."),
        new(Features.Sso, "Вход через свой IdP", "Сотрудники входят через каталог компании (SAML, OIDC)."),
        new(Features.DedicatedCluster, "Выделенный кластер", "База компании на своём кластере PostgreSQL с синхронной репликой."),
    ];

    public static FeatureInfo? Find(string code) => All.FirstOrDefault(f => f.Code == code);

    /// <summary>The plans the platform starts with: Пробный (= Бизнес), Старт 690, Бизнес 2 490, Корпоративный от 9 400 BYN a month.</summary>
    public static IReadOnlyList<Plan> DefaultPlans()
    {
        var trial = Plan.Create("trial", "Пробный", 0, priceFrom: false, trial: true, order: 0);
        var start = Plan.Create("start", "Старт", 690, priceFrom: false, trial: false, order: 1);
        var business = Plan.Create("business", "Бизнес", 2490, priceFrom: false, trial: false, order: 2);
        var corporate = Plan.Create("corporate", "Корпоративный", 9400, priceFrom: true, trial: false, order: 3);

        start.SetOffer(Features.OrgStructure, Availability.AddOn, 190);
        start.SetOffer(Features.Informing, Availability.Included, null);

        foreach (var plan in new[] { business, trial })
        {
            foreach (var feature in new[] { Features.OrgStructure, Features.Informing, Features.ClientPortal, Features.PartnerPortal, Features.OpenApi, Features.Branding })
            {
                plan.SetOffer(feature, Availability.Included, null);
            }

            plan.SetOffer(Features.Analytics, Availability.AddOn, 490);
            plan.SetOffer(Features.Sso, Availability.AddOn, 390);
            plan.SetOffer(Features.DedicatedCluster, Availability.AddOn, 1200);
        }

        foreach (var feature in Features.All)
        {
            corporate.SetOffer(feature, Availability.Included, null);
        }

        // The limits of the canvas (B1, B2): users, files, contracts and letters grow 5–10 times from plan to plan.
        Limits(trial, users: 10, portal: 100, storageGb: 5, databaseGb: 5, contracts: 100, emails: (500, null), prints: (500, null), api: 1_000);
        Limits(start, users: 10, portal: null, storageGb: 20, databaseGb: 10, contracts: 300, emails: (2_000, 0.05m), prints: (1_000, 0.10m), api: null);
        Limits(business, users: 50, portal: 1_000, storageGb: 200, databaseGb: 50, contracts: 3_000, emails: (20_000, 0.03m), prints: (10_000, 0.05m), api: 10_000);
        Limits(corporate, users: 250, portal: 10_000, storageGb: 1_024, databaseGb: 500, contracts: 15_000, emails: (100_000, 0.02m), prints: (50_000, 0.03m), api: 100_000);
        return [trial, start, business, corporate];
    }

    public const long Gigabyte = 1L << 30;

    private static void Limits(
        Plan plan, long users, long? portal, long storageGb, long databaseGb, long contracts, (long Limit, decimal? Price) emails,
        (long Limit, decimal? Price) prints, long? api)
    {
        plan.SetQuota(QuotaResources.Users, users, QuotaKinds.Hard, null);
        plan.SetQuota(QuotaResources.PortalAccounts, portal, QuotaKinds.Hard, null);
        plan.SetQuota(QuotaResources.Storage, storageGb * Gigabyte, QuotaKinds.Hard, null);
        plan.SetQuota(QuotaResources.Database, databaseGb * Gigabyte, QuotaKinds.Soft, null);
        plan.SetQuota(QuotaResources.ActiveContracts, contracts, QuotaKinds.Soft, null);
        plan.SetQuota(QuotaResources.Emails, emails.Limit, emails.Price is null ? QuotaKinds.Hard : QuotaKinds.Overage, emails.Price);
        plan.SetQuota(QuotaResources.Prints, prints.Limit, prints.Price is null ? QuotaKinds.Hard : QuotaKinds.Overage, prints.Price);
        plan.SetQuota(QuotaResources.ApiCalls, api, QuotaKinds.Rate, null);
    }
}
