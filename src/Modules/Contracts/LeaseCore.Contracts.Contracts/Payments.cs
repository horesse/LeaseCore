using LeaseCore.SharedKernel.Payments;

namespace LeaseCore.Contracts.Contracts;

/// <summary>
/// PRD-8: query (Wolverine mediator) for what Billing does with a payment that is not in the contract currency: the
/// rule of the contract's product. A system query: payments are matched against every contract of the tenant.
/// </summary>
public sealed record GetContractForeignCurrencyRule(long ContractId);

/// <param name="Rule">The rule of the contract's product.</param>
public sealed record ContractForeignCurrencyRule(long ContractId, ForeignCurrencyRule Rule);
