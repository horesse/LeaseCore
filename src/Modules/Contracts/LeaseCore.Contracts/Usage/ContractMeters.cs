using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Printing;
using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.Platform.Contracts;
using Marten;

namespace LeaseCore.Contracts.Usage;

/// <summary>The quota «Активные договоры»: the company's contracts in force, signed or active, in every unit.</summary>
internal sealed class ActiveContractsMeter(IContractsStore store, CurrentTenant tenant) : IUsageMeter
{
    public string Resource => QuotaResources.ActiveContracts;

    public async Task<long> MeasureAsync(UsageMonth month, CancellationToken ct)
    {
        await using var session = store.QuerySession(tenant.Required.Id);
        return await session.Query<Contract>().LongCountAsync(c => c.Status == ContractStatus.Signed || c.Status == ContractStatus.Active, ct);
    }
}

/// <summary>The quota «Печать в месяц»: the documents printed from contracts since the first day of the month.</summary>
internal sealed class PrintsMeter(IContractsStore store, CurrentTenant tenant) : IUsageMeter
{
    public string Resource => QuotaResources.Prints;

    public async Task<long> MeasureAsync(UsageMonth month, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(month);
        await using var session = store.QuerySession(tenant.Required.Id);
        return await session.Query<PrintedDocument>().LongCountAsync(d => d.PrintedAt >= month.Start, ct);
    }
}
