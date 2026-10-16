using System.Text.Json.Nodes;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Contracts.Characteristics;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Infrastructure.EventSourcing;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.Origination.Contracts;
using LeaseCore.Parties.Contracts;
using LeaseCore.Platform.Contracts;
using LeaseCore.Products.Contracts;
using LeaseCore.Reference.Contracts;
using LeaseCore.SharedKernel.Errors;
using Marten;
using Microsoft.Extensions.Logging;
using Wolverine;

namespace LeaseCore.Contracts.Conclusion;

/// <summary>What the conclusion dialog shows before the contract exists.</summary>
/// <param name="NumberPattern">CTR-2: the number with the counter hidden, e.g. <c>AGRO-2026-······</c>.</param>
/// <param name="Problems">Why the contract cannot be concluded now; empty when it can.</param>
public sealed record ConclusionPreview(string NumberPattern, string? ClientName, [property: SharedKernel.Masking.Sensitive] ClientComplianceStatus? ClientCompliance, IReadOnlyList<string> Problems);

/// <summary>
/// CTR-1: concludes a contract from an approved application. First everything is read from the other modules with the
/// caller's visibility (ORG-4): the application, its product version, the parties, the schemas and dictionary names
/// on the signing date; the product recomputes the formulas (FRM-8) and the schedule is built (SCH-1–3). Then the
/// contract's transaction takes the number (CTR-2) and starts the stream with the conclusion and the first revision;
/// the caller cascades the messages: <see cref="ContractConcluded"/> marks the application «договор заключён» and
/// moves the deal on, <see cref="RevisionSigned"/> opens the contract account in Billing (PAY-1).
/// </summary>
public sealed class ContractConclusion(IMessageBus bus, UnitScope scope, TenantUsage usage, ILogger<ContractConclusion> logger)
{
    public async Task<ConclusionPreview> PreviewAsync(long applicationId, DateOnly signedOn, DateOnly today, CancellationToken ct)
    {
        var (application, client) = await LoadApplicationAsync(applicationId, ct);
        var product = await bus.InvokeAsync<ProductVersionSummary>(new GetProductVersionSummary(application.ProductVersionId), ct);
        var pattern = ContractNumberMask.CounterKey(product.Contract.NumberMask, product.ProductCode, signedOn).Replace("{#}", new string('·', 6), StringComparison.Ordinal);
        return new ConclusionPreview(pattern, client?.DisplayName, client?.Compliance, SnapshotBuilder.Check(application, client, signedOn, today));
    }

    public async Task<(Contract Contract, IReadOnlyList<object> Messages)> ConcludeAsync(
        IDocumentSession session, long applicationId, DateOnly signedOn, DateOnly today, Actor actor, DateTimeOffset now, CancellationToken ct)
    {
        var (application, client) = await LoadApplicationAsync(applicationId, ct);
        if (SnapshotBuilder.Check(application, client, signedOn, today) is { Count: > 0 } problems)
        {
            throw application.Status == ApplicationState.Contracted
                ? new ConflictException(problems[0])
                : new DomainException(string.Join(" ", problems));
        }

        // A soft limit of the plan: 10% over the active contracts, then a new one waits for a bigger plan.
        await usage.EnsureRoomAsync(QuotaResources.ActiveContracts, 1, ct);
        var viewer = scope.RequireViewer();
        var product = await bus.InvokeAsync<ProductVersionSummary>(new GetProductVersionSummary(application.ProductVersionId), ct);
        var parties = (await bus.InvokeAsync<PartySnapshots>(
            new GetPartySnapshots(SnapshotBuilder.PartyIds(application), viewer), ct)).Parties;
        var schemas = (await bus.InvokeAsync<AssetSchemaVersions>(
            new GetAssetSchemaVersions(application.Items.Select(i => i.SchemaVersionId).ToList()), ct)).Schemas;

        var names = new List<DictionaryNames>();
        foreach (var date in new[] { signedOn, application.Date }.Distinct())
        {
            var entries = new Dictionary<string, IReadOnlyList<DictionaryEntryRef>>(StringComparer.Ordinal);
            foreach (var code in SnapshotBuilder.DictionaryCodes(schemas))
            {
                entries[code] = (await bus.InvokeAsync<ActiveDictionaryEntries>(new GetActiveDictionaryEntries(code, date), ct)).Entries;
            }

            names.Add(new DictionaryNames(date, entries));
        }

        // FRM-7: the formulas run on the application's data and date, as when it was approved; FRM-8 keeps both sides.
        var evaluation = await bus.InvokeAsync<ProductTermsEvaluation>(
            new EvaluateProductTerms(application.ProductVersionId, SnapshotBuilder.ToProductTerms(application, client!)), ct);
        var schedule = await bus.InvokeAsync<PaymentSchedule>(SnapshotBuilder.ToScheduleQuery(application, product, evaluation, signedOn), ct);
        var snapshot = SnapshotBuilder.Build(new ConclusionInputs(application, product, parties, schemas, evaluation, names), schedule, signedOn);

        // CHR-7: a unique value (a VIN) may have gone into another contract since the application was approved.
        foreach (var item in snapshot.Items)
        {
            foreach (var field in schemas.First(s => s.SchemaVersionId == item.SchemaVersionId).Fields.Where(f => f.Characteristic.IsUnique))
            {
                if (item.Values[field.Characteristic.Code] is JsonValue value
                    && (await UniqueCharacteristicsHandler.FindAsync(session, field.Characteristic.Code, value, null, ct)).Count > 0)
                {
                    throw new ConflictException($"«{field.Characteristic.Name}» {UniqueCharacteristicsHandler.Text(value)} уже есть в действующем договоре: договор по заявлению {application.Number} не заключить.");
                }
            }
        }

        // ORG-19: concluding writes a contract of the application's unit, so the deal manager's role must hold there.
        scope.EnsureWritable(application.OwnerUnitPath);

        // ORG-3: the contract belongs to the unit of the application, not of whoever concludes it. The counter's row stays
        // locked until the stream commits: conclusions under one key take numbers one after another, and a conclusion
        // that rolls back gives its number back (CTR-2).
        await session.BeginTransactionAsync(ct);
        var key = ContractNumberMask.CounterKey(product.Contract.NumberMask, product.ProductCode, signedOn);
        var number = ContractNumberMask.Render(product.Contract.NumberMask, product.ProductCode, signedOn, await NextNumberAsync(session, key, ct));
        var id = await session.NextIdAsync(ContractsModule.ContractIds, ct);
        var revisionId = await session.NextIdAsync(ContractsModule.RevisionIds, ct);
        var concluded = Contract.Conclude(id, number, snapshot, signedOn, application.OwnerUnitId, application.OwnerUnitPath, application.PartnerIds, actor, now);
        var initial = Contract.Initial(revisionId, snapshot, schedule, signedOn, actor, now);
        session.Events.StartStream<Contract>(ModuleEventStore.StreamKey(id), concluded, initial);
        ContractsLog.Concluded(logger, number, id, signedOn, application.Id);

        var first = schedule.Lines.Where(l => l.Total > 0).MinBy(l => l.Date);
        return (Contract.Create(concluded).After(initial),
        [
            new ContractChanged(id),
            new ContractConcluded(
                id, number, application.Id, revisionId, signedOn, now, actor.Subject, actor.Name, snapshot.Client.Party.Id, snapshot.Terms.Currency,
                schedule.Cost, first?.Date, first?.Total, application.OwnerUnitPath),
            new RevisionSigned(id, revisionId),
        ]);
    }

    private async Task<(ApplicationForContract Application, PartySnapshot? Client)> LoadApplicationAsync(long applicationId, CancellationToken ct)
    {
        var viewer = scope.RequireViewer();
        var application = await bus.InvokeAsync<ApplicationForContract?>(new GetApplicationForContract(applicationId, viewer), ct)
            ?? throw new NotFoundException($"Заявление {applicationId} не найдено.");
        PartySnapshot? client = null;
        if (application.ClientId is { } clientId)
        {
            client = (await bus.InvokeAsync<PartySnapshots>(new GetPartySnapshots([clientId], viewer), ct)).Parties.SingleOrDefault();
        }

        return (application, client);
    }

    /// <summary>
    /// CTR-2: the next value of the counter under <paramref name="key"/>, inside the session's transaction. The upsert
    /// locks the counter's row until the transaction ends, so there are no gaps.
    /// </summary>
    private static async Task<long> NextNumberAsync(IDocumentSession session, string key, CancellationToken ct)
    {
        var values = await session.QueryAsync<long>(
            // Marten runs raw SQL as is only when it begins with select (or with … select).
            $"""
            with counter as (
                insert into {ContractsModule.Schema}.{ContractsModule.NumberCounters} (key, last_value) values (?, 1)
                on conflict (key) do update set last_value = {ContractsModule.NumberCounters}.last_value + 1
                returning last_value)
            select last_value from counter
            """,
            ct,
            key);
        return values.Single();
    }
}
