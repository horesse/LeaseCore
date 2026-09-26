using System.Text.Json;
using System.Text.Json.Nodes;
using LeaseCore.Billing.Contracts;
using LeaseCore.Contracts.Contracts;
using Wolverine;

namespace LeaseCore.Search.Index;

/// <summary>A register hit: the contract as Contracts projected it and its account as Billing summarized it (SRC-1).</summary>
public sealed record IndexedContract(ContractSearchDocument Contract, decimal Overdue, DateOnly? OverdueSince, decimal Advance);

/// <summary>
/// SRC-1: the contract projection in Elasticsearch; Contracts is the source of the contract and Billing of its overdue
/// amount, both re-read through the mediator.
/// </summary>
public sealed class ContractIndex(ElasticsearchClient elastic, IMessageBus bus)
{
    private const int RebuildPage = 500;

    public async Task EnsureCreatedAsync(CancellationToken ct)
    {
        if (!await elastic.ExistsAsync(ContractIndexMapping.Name, ct))
        {
            try
            {
                await elastic.SendAsync(HttpMethod.Put, ContractIndexMapping.Name, ContractIndexMapping.Definition(), ct);
            }
            catch (HttpRequestException e) when (e.Message.Contains("resource_already_exists_exception", StringComparison.Ordinal))
            {
                // Another instance created it first.
            }
        }
    }

    /// <summary>Re-reads the contracts and replaces their documents; searchable when the call returns.</summary>
    public async Task ReindexAsync(IReadOnlyList<long> ids, CancellationToken ct)
    {
        var documents = await bus.InvokeAsync<ContractSearchDocuments>(new GetContractSearchDocuments(ids), ct);
        await WriteAsync(documents.Contracts, "wait_for", ct);
    }

    /// <summary>Indexes every contract, page by page; returns how many.</summary>
    public async Task<int> RebuildAsync(CancellationToken ct)
    {
        await EnsureCreatedAsync(ct);
        var count = 0;
        var after = 0L;
        while (true)
        {
            var page = await bus.InvokeAsync<ContractSearchDocuments>(new GetContractSearchDocuments(null, after, RebuildPage), ct);
            if (page.Contracts.Count == 0)
            {
                break;
            }

            await WriteAsync(page.Contracts, "false", ct);
            count += page.Contracts.Count;
            after = page.Contracts[^1].Id;
        }

        await elastic.SendAsync(HttpMethod.Post, $"{ContractIndexMapping.Name}/_refresh", null, ct);
        return count;
    }

    public async Task<(IReadOnlyList<IndexedContract> Items, int Total)> SearchAsync(JsonObject query, CancellationToken ct)
    {
        var result = await elastic.SendAsync(HttpMethod.Post, $"{ContractIndexMapping.Name}/_search", query, ct);
        var hits = result?["hits"];
        var total = hits?["total"]?["value"]?.GetValue<int>() ?? 0;
        var items = hits?["hits"]?.AsArray()
            .Select(h => h!["_source"]!)
            .Select(source => new IndexedContract(
                source.Deserialize<ContractSearchDocument>(ElasticsearchClient.Json)!,
                source["overdue"]?.GetValue<decimal>() ?? 0,
                source["overdueSince"]?.GetValue<string>() is { } since ? DateOnly.Parse(since, System.Globalization.CultureInfo.InvariantCulture) : null,
                source["advance"]?.GetValue<decimal>() ?? 0))
            .ToList() ?? [];
        return (items, total);
    }

    private async Task WriteAsync(IReadOnlyList<ContractSearchDocument> contracts, string refresh, CancellationToken ct)
    {
        if (contracts.Count == 0)
        {
            return;
        }

        var accounts = (await bus.InvokeAsync<AccountSummaries>(new GetAccountSummaries(contracts.Select(c => c.Id).ToList()), ct)).Accounts
            .ToDictionary(a => a.ContractId);

        await elastic.BulkAsync(
            $"{ContractIndexMapping.Name}/_bulk?refresh={refresh}",
            contracts.SelectMany(c => new JsonNode[]
            {
                new JsonObject { ["index"] = new JsonObject { ["_id"] = c.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) } },
                ContractIndexMapping.Document(c, accounts.GetValueOrDefault(c.Id)),
            }),
            ct);
    }
}
