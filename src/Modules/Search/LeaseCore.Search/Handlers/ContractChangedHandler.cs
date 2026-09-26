using LeaseCore.Billing.Contracts;
using LeaseCore.Contracts.Contracts;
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
