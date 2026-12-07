using LeaseCore.Origination.Domain;
using LeaseCore.Reference.Contracts;
using LeaseCore.SharedKernel.Errors;
using Wolverine;

namespace LeaseCore.Origination.Checking;

internal static class PurchaseCurrencies
{
    public static async Task<ApplicationDocument> ResolveAsync(
        IMessageBus bus, ApplicationDocument document, DateOnly date, FieldErrors? errors, CancellationToken ct)
    {
        var financingCurrency = document.Terms?.Currency;
        var hasExplicitCurrency = document.ItemList.Any(i => i.PurchaseCurrency is not null) || document.Collateral is { Count: > 0 };
        HashSet<string> allowed = !hasExplicitCurrency ? [] : (await bus.InvokeAsync<ActiveDictionaryEntries>(
            new GetActiveDictionaryEntries("currencies", date), ct)).Entries.Select(e => e.Code).ToHashSet(StringComparer.Ordinal);
        if (document.Collateral?.Any(c => c.Currency is { } currency && !allowed.Contains(currency)) == true)
            errors?.Add("collateral", "Выберите валюты залогов из справочника на дату заявления.");
        var rates = new Dictionary<string, decimal?>(StringComparer.Ordinal);

        async Task<decimal?> RateAsync(string code)
        {
            if (rates.TryGetValue(code, out var saved)) return saved;
            try
            {
                var rate = await bus.InvokeAsync<ExchangeRateDto>(new GetExchangeRate(code, date), ct);
                return rates[code] = rate.PerUnit;
            }
            catch (NotFoundException)
            {
                return rates[code] = null;
            }
        }

        var items = new List<LeaseItem>(document.ItemList.Count);
        foreach (var item in document.ItemList)
        {
            var path = $"items[{items.Count}].purchaseCurrency";
            var currency = item.PurchaseCurrency;
            decimal? rate = null;
            if (currency is not null)
            {
                if (!allowed.Contains(currency))
                {
                    errors?.Add(path, "Выберите валюту стоимости из справочника на дату заявления.");
                }
                else if (item.Cost.HasValue && !string.IsNullOrEmpty(financingCurrency) && currency != financingCurrency)
                {
                    var source = await RateAsync(currency);
                    var target = await RateAsync(financingCurrency);
                    if (source is > 0 && target is > 0)
                        rate = source.Value / target.Value;
                    else
                        errors?.Add(path, $"В НСИ нет курса { (source is not > 0 ? currency : financingCurrency) } на дату заявления {date:dd.MM.yyyy}.");
                }
            }
            var valued = item with { PurchaseExchangeRate = rate };
            if (item.NetCost > 0 && valued.CostIn(financingCurrency) == 0)
                errors?.Add($"items[{items.Count}].cost", "После пересчёта стоимость должна быть больше нуля.");
            items.Add(valued);
        }

        return document with { Items = items };
    }
}
