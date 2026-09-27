using LeaseCore.Billing.Contracts;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Search.Index;

namespace LeaseCore.Search.Handlers;

/// <summary>SRC-1: the register follows every change of a contract from the outbox; a failure is retried by Wolverine.</summary>
public static class ContractChangedHandler
{
    public static Task Handle(ContractChanged message, ContractIndex index, CancellationToken ct) =>
        index.ReindexAsync([message.ContractId], ct);
}

/// <summary>SRC-1: the register shows the account's overdue amount, so it follows Billing too.</summary>
public static class AccountChangedHandler
{
    public static Task Handle(AccountChanged message, ContractIndex index, CancellationToken ct) =>
        index.ReindexAsync([message.ContractId], ct);
}

/// <summary>
/// ORG-11: a unit moved and the database has the new paths: the contracts indexed under the old one are read again, so
/// the register filters them by the new tree.
/// </summary>
public static class UnitMoveCompletedIndexHandler
{
    public static Task Handle(UnitMoveCompleted message, ContractIndex index, CancellationToken ct) => index.ReindexUnitAsync(message.From, ct);
}
