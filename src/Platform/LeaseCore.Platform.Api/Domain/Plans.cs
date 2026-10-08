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
    private readonly List<PlanFeature> _features = [];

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

    public static Plan Create(string code, string name, decimal monthlyPrice, bool priceFrom, bool trial, int order) =>
        new() { Code = code, Name = name, MonthlyPrice = monthlyPrice, PriceFrom = priceFrom, Trial = trial, Order = order };

    public void Rename(string name, decimal monthlyPrice, bool priceFrom)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfNegative(monthlyPrice);
        Name = name.Trim();
        MonthlyPrice = monthlyPrice;
        PriceFrom = priceFrom;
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
