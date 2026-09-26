using LeaseCore.Contracts.Domain;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Parties.Contracts;
using LeaseCore.Products.Contracts;
using LeaseCore.Reference.Contracts;
using Wolverine;

namespace LeaseCore.Contracts.Conclusion;

/// <summary>
/// E4: something the revision copied that has changed since in its source. The revision itself never changes; this
/// only tells the reader what the cards, dictionaries and product say today.
/// </summary>
/// <param name="Path">Where it shows: <c>client</c>, <c>party:{id}</c>, <c>dictionary:{dictionary}:{code}</c> or <c>product</c>.</param>
public sealed record ContractChange(string Path, string Label, string Then, string Now);

/// <summary>E4: compares the snapshot of a revision with the current parties, dictionaries and product.</summary>
public sealed class ContractChanges(IMessageBus bus, UnitScope scope)
{
    public async Task<IReadOnlyList<ContractChange>> FindAsync(Contract contract, Revision revision, DateOnly today, CancellationToken ct)
    {
        var snapshot = revision.Snapshot;
        var (unitId, unitPath) = scope.RequireUnit();
        var cards = new[] { snapshot.Client }
            .Concat(snapshot.Suppliers)
            .Concat(snapshot.Participants.Select(p => p.Card))
            .DistinctBy(c => c.Party.Id)
            .ToList();
        var current = (await bus.InvokeAsync<PartySummaries>(
            new GetPartySummaries(cards.Select(c => c.Party.Id).ToList(), unitId, unitPath.ToString()), ct)).Parties.ToDictionary(p => p.Id);

        var namesToday = new Dictionary<string, IReadOnlyList<DictionaryEntryRef>>(StringComparer.Ordinal);
        foreach (var code in snapshot.Dictionaries.Select(d => d.DictionaryCode).Distinct(StringComparer.Ordinal))
        {
            namesToday[code] = (await bus.InvokeAsync<ActiveDictionaryEntries>(new GetActiveDictionaryEntries(code, today), ct)).Entries;
        }

        var active = await bus.InvokeAsync<ActiveProductVersion>(new GetActiveProductVersion(contract.ProductId, today), ct);
        ProductVersionSummary? activeVersion = active.ProductVersionId is { } id && id != snapshot.Product.VersionId
            ? await bus.InvokeAsync<ProductVersionSummary>(new GetProductVersionSummary(id), ct)
            : null;

        return Compare(snapshot, current, new DictionaryNames(today, namesToday), activeVersion);
    }

    /// <summary>The comparison itself, a pure function of what the modules answered today.</summary>
    public static IReadOnlyList<ContractChange> Compare(
        RevisionSnapshot snapshot, IReadOnlyDictionary<long, PartySummary> parties, DictionaryNames today, ProductVersionSummary? activeVersion)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(parties);
        ArgumentNullException.ThrowIfNull(today);
        var changes = new List<ContractChange>();

        void Party(PartyCard card, string path, string label)
        {
            if (parties.TryGetValue(card.Party.Id, out var now) && now.DisplayName != card.Party.DisplayName
                && changes.All(c => c.Path != path))
            {
                changes.Add(new ContractChange(path, label, card.Party.DisplayName, now.DisplayName));
            }
        }

        Party(snapshot.Client, "client", "Лизингополучатель");
        foreach (var supplier in snapshot.Suppliers)
        {
            Party(supplier, $"party:{supplier.Party.Id}", "Поставщик");
        }

        foreach (var participant in snapshot.Participants)
        {
            Party(participant.Card, $"party:{participant.Card.Party.Id}", participant.RoleName);
        }

        foreach (var value in snapshot.Dictionaries)
        {
            var name = today.Find(value.DictionaryCode, value.Code);
            if (value.Name is not null && name != value.Name)
            {
                changes.Add(new ContractChange(
                    $"dictionary:{value.DictionaryCode}:{value.Code}", "Значение справочника", value.Name, name ?? "запись больше не действует"));
            }
        }

        if (activeVersion is not null)
        {
            changes.Add(new ContractChange(
                "product",
                "Продукт",
                $"{snapshot.Product.Name}, версия {snapshot.Product.VersionNumber}",
                $"{activeVersion.ProductName}, версия {activeVersion.Number}" + (activeVersion.ValidFrom is { } from ? $" с {from:dd.MM.yyyy}" : string.Empty)));
        }

        return changes;
    }
}
