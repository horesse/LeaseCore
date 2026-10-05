using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Revisions;
using LeaseCore.SharedKernel.Scoping;
using Marten;
using Wolverine.Attributes;
using Wolverine.Marten;

namespace LeaseCore.Contracts.Search;

/// <summary>SRC-1, SRC-2: the projection of a contract for the register in Elasticsearch.</summary>
[NonTransactional]
[SystemHandler("The search index holds every contract with its unit path; the register filters by the path (ORG-6).")]
[MartenStore(typeof(IContractsStore))]
public static class ContractSearchDocumentHandler
{
    public static async Task<ContractSearchDocuments> Handle(GetContractSearchDocuments query, IQuerySession session, CancellationToken ct)
    {
        var contracts = session.Query<Contract>();
        IReadOnlyList<Contract> page;
        if (query.Ids is { } ids)
        {
            var wanted = ids.ToArray();
            page = await contracts.Where(c => wanted.Contains(c.Id)).ToListAsync(ct);
        }
        else
        {
            page = await contracts.Where(c => c.Id > query.AfterId).OrderBy(c => c.Id).Take(Math.Clamp(query.Take, 1, 2000)).ToListAsync(ct);
        }

        var revisions = await session.LoadManyAsync<Revision>(ct, page.Select(c => RevisionTimeline.Latest(c.Revisions).Id));
        var byId = revisions.ToDictionary(r => r.Id);
        return new ContractSearchDocuments(page
            .OrderBy(c => c.Id)
            .Select(c => ToDocument(c, byId[RevisionTimeline.Latest(c.Revisions).Id]))
            .ToList());
    }

    public static ContractSearchDocument ToDocument(Contract contract, Revision current)
    {
        var snapshot = current.Snapshot;
        return new ContractSearchDocument(
            contract.Id,
            contract.Number,
            contract.Status.ToString(),
            contract.Compliance.ToString(),
            contract.SignedOn,
            contract.ProductId,
            contract.ProductName,
            contract.ClientId,
            contract.ClientName,
            snapshot.Client.Party.Unp,
            contract.ApplicationId,
            contract.ApplicationNumber,
            contract.Currency,
            contract.Cost,
            contract.Financed,
            contract.TermMonths,
            contract.ConcludedBy,
            contract.ConcludedByName,
            contract.OwnerUnitId,
            contract.OwnerUnitPath,
            contract.PartnerIds,
            snapshot.Items.Select(i => i.AssetTypeName).Distinct(StringComparer.Ordinal).ToList(),
            snapshot.Items
                .SelectMany(i => i.Characteristics.Where(c => !c.Sensitive && c.Value is not null).Select(c => ToCharacteristic(i.Index, c)))
                .OfType<SearchCharacteristic>()
                .ToList());
    }

    private static SearchCharacteristic? ToCharacteristic(int item, CharacteristicValue value)
    {
        var node = value.Value!;
        try
        {
            return value.Type switch
            {
                "Integer" or "Decimal" or "Money" => new(item, value.Code, null, node.GetValue<decimal>(), null, null, null, null),
                "Boolean" => new(item, value.Code, null, null, node.GetValue<bool>(), null, null, null),
                "Date" => new(item, value.Code, null, null, null, DateOnly.ParseExact(node.GetValue<string>(), "yyyy-MM-dd", CultureInfo.InvariantCulture), null, null),
                "Dictionary" => new(item, value.Code, null, null, null, null, [node.GetValue<string>()], value.Display),
                "MultiDictionary" => new(
                    item, value.Code, null, null, null, null, node.AsArray().Select(n => n!.GetValue<string>()).ToList(), value.Display),
                _ => new(item, value.Code, node.GetValue<string>(), null, null, null, null, null),
            };
        }
        catch (Exception e) when (e is InvalidOperationException or FormatException or JsonException)
        {
            // A value the snapshot kept in a shape its type does not describe is not searchable, not a failure.
            return null;
        }
    }
}
