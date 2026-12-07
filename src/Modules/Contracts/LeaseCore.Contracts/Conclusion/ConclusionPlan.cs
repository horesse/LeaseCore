using LeaseCore.Origination.Contracts;
using LeaseCore.Products.Contracts;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Contracts.Conclusion;

public sealed record ContractGroup(IReadOnlyList<int> ItemIndexes, int? PaymentDay = null);

internal sealed record PlannedContract(ApplicationForContract Application, ProductTermsEvaluation Evaluation)
{
    public static IReadOnlyList<ContractGroup> Validate(ApplicationForContract application, IReadOnlyList<ContractGroup>? groups)
    {
        var indexes = Enumerable.Range(0, application.Items.Count).ToArray();
        if (groups is null)
        {
            return [new ContractGroup(indexes)];
        }

        if (groups.Count == 0 || groups.Count > indexes.Length
            || groups.Any(g => g?.ItemIndexes is not { Count: > 0 } || g.PaymentDay is < 1 or > 28)
            || !groups.SelectMany(g => g.ItemIndexes).Order().SequenceEqual(indexes))
        {
            throw new DomainException("Распределите каждый предмет ровно в один договор. День платежа должен быть от 1 до 28.");
        }

        if (groups.Count > 1 && application.Collateral is { Count: > 0 })
        {
            throw new DomainException("Для заявления с залогом доступен один договор на все предметы.");
        }

        return groups;
    }

    public static IReadOnlyList<PlannedContract> Build(
        ApplicationForContract application, ProductTermsEvaluation evaluation, IReadOnlyList<ContractGroup> groups)
    {
        var plans = new List<PlannedContract>(groups.Count);
        var terms = application.Terms ?? throw new DomainException("В заявлении не заполнены условия.");
        var total = application.Items.Sum(i => i.Cost);
        decimal cumulative = 0;
        decimal premiumAllocated = 0;
        foreach (var group in groups)
        {
            var indexes = group.ItemIndexes.Order().ToArray();
            var items = indexes.Select(i => application.Items[i]).ToArray();
            cumulative += items.Sum(i => i.Cost);
            decimal? premium = terms.MonthlyInsurancePremium;
            if (groups.Count > 1 && premium.HasValue)
            {
                var target = Math.Round(premium.Value * cumulative / total, 2, MidpointRounding.AwayFromZero);
                premium = target - premiumAllocated;
                premiumAllocated = target;
            }

            var valuations = application.Leaseback?.Valuations;
            var leaseback = application.Leaseback is null || valuations is null ? application.Leaseback
                : application.Leaseback with
                {
                    Valuations = indexes.SelectMany((original, local) =>
                        valuations.Where(v => v.ItemIndex == original).Select(v => v with { ItemIndex = local })).ToList(),
                };
            var partners = groups.Count == 1 ? application.PartnerIds
                : items.Select(i => i.SupplierId)
                    .Concat(application.Participants.Where(p => p.Role == "Agent").Select(p => (long?)p.PartyId))
                    .Append(application.CreatedByPartnerId).OfType<long>().Intersect(application.PartnerIds).ToArray();
            var itemTerms = indexes.SelectMany((original, local) => evaluation.Items
                .Where(t => t.Index == original).Select(t => t with { Index = local })).ToList();
            plans.Add(new PlannedContract(
                application with
                {
                    Items = items,
                    Terms = terms with { PaymentDay = group.PaymentDay ?? terms.PaymentDay, MonthlyInsurancePremium = premium },
                    Leaseback = leaseback,
                    PartnerIds = partners,
                },
                evaluation with { Items = itemTerms }));
        }

        return plans;
    }
}
