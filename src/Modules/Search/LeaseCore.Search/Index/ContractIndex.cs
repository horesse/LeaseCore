using System.Text.Json;
using System.Text.Json.Nodes;
using LeaseCore.Billing.Contracts;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Infrastructure.Tenancy;
using Wolverine;

namespace LeaseCore.Search.Index;

/// <summary>A register hit: the contract as Contracts projected it and its account as Billing summarized it (SRC-1).</summary>
public sealed record IndexedContract(ContractSearchDocument Contract, decimal Overdue, DateOnly? OverdueSince, decimal Advance);

/// <summary>
/// SRC-1: the contract projection in Elasticsearch; Contracts is the source of the contract and Billing of its overdue
/// amount, both re-read through the mediator. Every tenant has an index of its own (<c>neman-contracts-v2</c>): the
/// cluster is shared, the contracts are not (docs/multitenancy.md).
/// </summary>
public sealed class ContractIndex(ElasticsearchClient elastic, IMessageBus bus, CurrentTenant tenant)
{
    private const int RebuildPage = 500;

    /// <summary>The index of the current tenant.</summary>
    public string Name => $"{tenant.Required.Id}-{ContractIndexMapping.Name}";

    public async Task EnsureCreatedAsync(CancellationToken ct)
    {
        if (!await elastic.ExistsAsync(Name, ct))
        {
            try
            {
                await elastic.SendAsync(HttpMethod.Put, Name, ContractIndexMapping.Definition(), ct);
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

        await elastic.SendAsync(HttpMethod.Post, $"{Name}/_refresh", null, ct);
        return count;
    }

    /// <summary>
    /// ORG-11: re-reads every contract indexed under <paramref name="path"/> (the unit and below), page by page. Run once
    /// the database has the new paths, so the documents come back with them.
    /// </summary>
    public async Task<int> ReindexUnitAsync(string path, CancellationToken ct)
    {
        var count = 0;
        JsonArray? after = null;
        while (true)
        {
            var query = new JsonObject
            {
                ["size"] = RebuildPage,
                ["_source"] = false,
                ["sort"] = new JsonArray(new JsonObject { ["id"] = "asc" }),
                ["query"] = new JsonObject
                {
                    ["bool"] = new JsonObject
                    {
                        ["should"] = new JsonArray(
                            new JsonObject { ["term"] = new JsonObject { ["ownerUnitPath"] = path } },
                            new JsonObject { ["prefix"] = new JsonObject { ["ownerUnitPath"] = path + "." } }),
                        ["minimum_should_match"] = 1,
                    },
                },
            };
            if (after is not null)
            {
                query["search_after"] = after;
            }

            var hits = (await elastic.SendAsync(HttpMethod.Post, $"{Name}/_search", query, ct))?["hits"]?["hits"]?.AsArray() ?? [];
            if (hits.Count == 0)
            {
                return count;
            }

            var ids = hits.Select(h => long.Parse(h!["_id"]!.GetValue<string>(), System.Globalization.CultureInfo.InvariantCulture)).ToList();
            await ReindexAsync(ids, ct);
            count += ids.Count;
            after = hits[^1]!["sort"]!.DeepClone().AsArray();
        }
    }

    public async Task<(IReadOnlyList<IndexedContract> Items, int Total)> SearchAsync(JsonObject query, CancellationToken ct)
    {
        var result = await elastic.SendAsync(HttpMethod.Post, $"{Name}/_search", query, ct);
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
            $"{Name}/_bulk?refresh={refresh}",
            contracts.SelectMany(c => new JsonNode[]
            {
                new JsonObject { ["index"] = new JsonObject { ["_id"] = c.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) } },
                ContractIndexMapping.Document(c, accounts.GetValueOrDefault(c.Id)),
            }),
            ct);
    }
}
