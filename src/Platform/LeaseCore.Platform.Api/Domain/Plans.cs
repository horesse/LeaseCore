using LeaseCore.Platform.Contracts;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Platform.Api.Domain;

/// <summary>How a plan offers a paid function (docs/platform.md, «Фича-флаги и платные функции»).</summary>
public enum Availability
{
    /// <summary>Not offered: only an exception of the platform gives it.</summary>
    None,

    /// <summary>In the plan's price.</summary>
    Included,

    /// <summary>Bought on top, for <see cref="PlanFeature.AddOnPrice"/> a month.</summary>
    AddOn,
}

/// <summary>A plan of the platform: its price and what it offers of every paid function. The core of LeaseCore is in every plan.</summary>
public sealed class Plan
{
    /// <summary>How long a company works on after the due day of an unpaid invoice, by default.</summary>
    public const int DefaultGraceDays = 14;

    private readonly List<PlanFeature> _features = [];
    private readonly List<PlanQuota> _quotas = [];

    private Plan()
    {
    }

    /// <summary><c>trial</c>, <c>start</c>, <c>business</c>, <c>corporate</c>.</summary>
    public string Code { get; private set; } = null!;

    public string Name { get; private set; } = null!;

    /// <summary>BYN a month; the trial costs nothing.</summary>
    public decimal MonthlyPrice { get; private set; }

    /// <summary>The price is where it starts («от 9 400»): the contract fixes the rest.</summary>
    public bool PriceFrom { get; private set; }

    /// <summary>A plan for the first days of a company, not to be chosen later.</summary>
    public bool Trial { get; private set; }

    public int Order { get; private set; }

    public IReadOnlyList<PlanFeature> Features => _features;

    /// <summary>The limits of the plan (<see cref="QuotaResources"/>); a resource it does not name has no limit.</summary>
    public IReadOnlyList<PlanQuota> Quotas => _quotas;

    /// <summary>Days after the due day of an unpaid invoice before the company is suspended.</summary>
    public int GraceDays { get; private set; } = DefaultGraceDays;

    /// <summary>
    /// Out of sale: a new company or a change of plan cannot choose it, the companies on it stay and pay as before
    /// (docs/platform.md, «Конструктор тарифов»).
    /// </summary>
    public bool Archived { get; private set; }

    public static Plan Create(string code, string name, decimal monthlyPrice, bool priceFrom, bool trial, int order) =>
        new() { Code = code, Name = name, MonthlyPrice = monthlyPrice, PriceFrom = priceFrom, Trial = trial, Order = order };

    /// <summary>A new plan of the constructor (B3): empty, or a copy of <paramref name="source"/>'s offer, limits and grace period.</summary>
    public static Plan Design(string code, string name, decimal monthlyPrice, bool priceFrom, int order, Plan? source)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        var plan = Create(code, "", 0, false, false, order);
        plan.Rename(name, monthlyPrice, priceFrom);
        if (source is not null)
        {
            plan._features.AddRange(source._features);
            plan._quotas.AddRange(source._quotas);
            plan.GraceDays = source.GraceDays;
        }

        return plan;
    }

    /// <summary>Takes the plan out of sale, or back with <paramref name="archived"/> <see langword="false"/>.</summary>
    public void Archive(bool archived)
    {
        if (archived && Trial)
        {
            throw new DomainException("Пробный тариф нужен каждой новой компании: его не убрать из продажи.");
        }

        Archived = archived;
    }

    /// <summary>A new company or a change of plan may choose it.</summary>
    public void EnsureOnSale()
    {
        if (Archived)
        {
            throw new DomainException($"Тариф «{Name}» снят с продажи.");
        }
    }

    public void Rename(string name, decimal monthlyPrice, bool priceFrom)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfNegative(monthlyPrice);
        Name = name.Trim();
        MonthlyPrice = monthlyPrice;
        PriceFrom = priceFrom;
    }

    /// <summary>The grace period after the due day of an unpaid invoice.</summary>
    public void SetGraceDays(int days)
    {
        if (days is < 0 or > 90)
        {
            throw new DomainException("Льготный период: от 0 до 90 дней.");
        }

        GraceDays = days;
    }

    /// <summary>The plan's limit of <paramref name="resource"/>, or <see langword="null"/> when it has none.</summary>
    public PlanQuota? Quota(string resource) => _quotas.FirstOrDefault(q => q.Resource == resource);

    /// <summary>
    /// Sets the limit of <paramref name="resource"/>; <see langword="null"/> <paramref name="limit"/> takes it away. Only
    /// an overage has a price, per unit over the limit (per letter, per document, per gigabyte).
    /// </summary>
    public void SetQuota(string resource, long? limit, string kind, decimal? overagePrice)
    {
        if (!QuotaResources.All.Contains(resource))
        {
            throw new DomainException($"Квоты {resource} нет.");
        }

        _quotas.RemoveAll(q => q.Resource == resource);
        if (limit is null)
        {
            return;
        }

        if (limit < 0)
        {
            throw new DomainException($"Лимит {resource} не может быть отрицательным.");
        }

        if (!QuotaKinds.All.Contains(kind))
        {
            throw new DomainException($"Вида превышения {kind} нет.");
        }

        if (kind == QuotaKinds.Overage && overagePrice is not > 0)
        {
            throw new DomainException($"У квоты {resource} с перерасходом должна быть цена перерасхода.");
        }

        _quotas.Add(new PlanQuota(resource, limit.Value, kind, kind == QuotaKinds.Overage ? overagePrice : null));
        _quotas.Sort((a, b) => ResourceOrder(a.Resource).CompareTo(ResourceOrder(b.Resource)));
    }

    private static int ResourceOrder(string resource)
    {
        for (var i = 0; i < QuotaResources.All.Count; i++)
        {
            if (QuotaResources.All[i] == resource)
            {
                return i;
            }
        }

        return int.MaxValue;
    }

    /// <summary>How the plan offers <paramref name="feature"/>.</summary>
    public PlanFeature Offer(string feature) =>
        _features.FirstOrDefault(f => f.Feature == feature) ?? new PlanFeature(feature, Availability.None, null);

    /// <summary>Sets what the plan offers of every function named; the others it does not mention stay as they are.</summary>
    public void SetOffer(string feature, Availability availability, decimal? addOnPrice)
    {
        if (!SharedKernel.Tenancy.Features.All.Contains(feature))
        {
            throw new DomainException($"Функции {feature} нет.");
        }

        if (availability == Availability.AddOn && addOnPrice is not > 0)
        {
            throw new DomainException($"У докупаемой функции {feature} должна быть цена.");
        }

        _features.RemoveAll(f => f.Feature == feature);
        _features.Add(new PlanFeature(feature, availability, availability == Availability.AddOn ? addOnPrice : null));
    }
}

/// <summary>What a plan offers of one paid function.</summary>
public sealed record PlanFeature(string Feature, Availability Availability, decimal? AddOnPrice);

/// <summary>
/// A limit of a plan: <paramref name="Limit"/> of <paramref name="Resource"/> (bytes for storage and the database) and
/// what happens over it (<see cref="QuotaKinds"/>); an overage costs <paramref name="OveragePrice"/> BYN per unit over
/// the limit (<see cref="Billing.OverageUnit"/>).
/// </summary>
public sealed record PlanQuota(string Resource, long Limit, string Kind, decimal? OveragePrice);
