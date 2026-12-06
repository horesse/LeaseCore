using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Infrastructure.EventSourcing;
using LeaseCore.Parties.Contracts;
using LeaseCore.Products.Contracts;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Payments;
using LeaseCore.SharedKernel.Scoping;
using Marten;
using Wolverine;
using Wolverine.Attributes;
using Wolverine.Marten;

namespace LeaseCore.Contracts.Payments;

/// <param name="SourceUnitId">ORG-16: the unit whose methods apply (the contract's own or its nearest ancestor with settings).</param>
/// <param name="Purpose">The payment purpose with the contract's number and date filled in.</param>
/// <param name="Methods">Every method of the unit and the product; those not offered carry the reason (PRD-8).</param>
public sealed record ContractPaymentMethods(
    long ContractId,
    string Number,
    string Currency,
    long? SourceUnitId,
    string? SourceUnitName,
    string? Recipient,
    string? RecipientUnp,
    string Purpose,
    ForeignCurrencyRule ForeignCurrency,
    IReadOnlyList<ResolvedPaymentMethod> Methods);

/// <summary>PRD-8: how to pay a contract: the methods of its unit (ORG-16) with what its product changes.</summary>
public sealed class ContractPaymentResolver(IMessageBus bus)
{
    public async Task<ContractPaymentMethods> ResolveAsync(Contract contract, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(contract);
        var unit = await bus.InvokeAsync<UnitPaymentSettingsResult>(new GetUnitPaymentSettings(contract.OwnerUnitPath), ct);
        var product = await bus.InvokeAsync<ProductPaymentRules>(new GetProductPaymentRules(contract.ProductId), ct);
        var currency = contract.BynSettlement ? "BYN" : contract.Currency;
        if (contract.BynSettlement)
        {
            product = product with { ForeignCurrency = ForeignCurrencyRule.ContractCurrencyOnly };
        }
        return new ContractPaymentMethods(
            contract.Id,
            contract.Number,
            currency,
            unit.SourceUnitId,
            unit.SourceUnitName,
            unit.Recipient,
            unit.RecipientUnp,
            PaymentPurpose.Render(unit.PurposeTemplate, contract.Number, contract.SignedOn),
            product.ForeignCurrency,
            PaymentMethodResolver.Resolve(unit.Methods, product, currency));
    }
}

/// <summary>PRD-8: Billing asks whether a payment in another currency may go to the contract.</summary>
[NonTransactional]
[SystemHandler("Billing matches a statement against every contract of the tenant, whatever unit the accountant is in.")]
[MartenStore(typeof(IContractsStore))]
public static class ContractForeignCurrencyRuleHandler
{
    public static async Task<ContractForeignCurrencyRule> Handle(GetContractForeignCurrencyRule query, IQuerySession session, IMessageBus bus, CancellationToken ct)
    {
        var contract = await session.LoadAsync<Contract>(ModuleEventStore.StreamKey(query.ContractId), ct)
            ?? throw new NotFoundException($"Договор {query.ContractId} не найден.");
        var rules = await bus.InvokeAsync<ProductPaymentRules>(new GetProductPaymentRules(contract.ProductId), ct);
        return new ContractForeignCurrencyRule(query.ContractId, rules.ForeignCurrency);
    }
}
