using System.Text.Json;
using System.Text.Json.Nodes;
using LeaseCore.Contracts.Contracts;
using Wolverine;

namespace LeaseCore.Search.Index;

/// <summary>SRC-1: the contract projection in Elasticsearch; Contracts is the source, re-read through the mediator.</summary>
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

    public async Task<(IReadOnlyList<ContractSearchDocument> Items, int Total)> SearchAsync(JsonObject query, CancellationToken ct)
    {
        var result = await elastic.SendAsync(HttpMethod.Post, $"{ContractIndexMapping.Name}/_search", query, ct);
        var hits = result?["hits"];
        var total = hits?["total"]?["value"]?.GetValue<int>() ?? 0;
        var items = hits?["hits"]?.AsArray()
            .Select(h => h!["_source"].Deserialize<ContractSearchDocument>(ElasticsearchClient.Json)!)
            .ToList() ?? [];
        return (items, total);
    }

    private async Task WriteAsync(IReadOnlyList<ContractSearchDocument> contracts, string refresh, CancellationToken ct)
    {
        if (contracts.Count == 0)
        {
            return;
        }

        await elastic.BulkAsync(
            $"{ContractIndexMapping.Name}/_bulk?refresh={refresh}",
            contracts.SelectMany(c => new JsonNode[]
            {
                new JsonObject { ["index"] = new JsonObject { ["_id"] = c.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) } },
                ContractIndexMapping.Document(c),
            }),
            ct);
    }
}
