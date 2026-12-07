using System.Text.Json.Nodes;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Contracts.Characteristics;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Infrastructure.EventSourcing;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Origination.Contracts;
using LeaseCore.Parties.Contracts;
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

public sealed record ContractBatchPreview(string NumberPattern, IReadOnlyList<PaymentSchedule> Schedules);
public sealed record ContractBatchResult(IReadOnlyList<ConcludedContractRef> Contracts);

/// <summary>
/// CTR-1: concludes a contract from an approved application. First everything is read from the other modules with the
/// caller's visibility (ORG-4): the application, its product version, the parties, the schemas and dictionary names
/// on the signing date; the product recomputes the formulas (FRM-8) and the schedule is built (SCH-1–3). Then the
/// contract's transaction takes the number (CTR-2) and starts the stream with the conclusion and the first revision;
/// the caller cascades the messages: <see cref="ContractConcluded"/> marks the application «договор заключён» and
/// moves the deal on, <see cref="RevisionSigned"/> opens the contract account in Billing (PAY-1).
/// </summary>
public sealed class ContractConclusion(IMessageBus bus, UnitScope scope, ILogger<ContractConclusion> logger)
{
    public async Task<ConclusionPreview> PreviewAsync(long applicationId, DateOnly signedOn, DateOnly today, CancellationToken ct)
    {
        var (application, client) = await LoadApplicationAsync(applicationId, ct);
        var product = await bus.InvokeAsync<ProductVersionSummary>(new GetProductVersionSummary(application.ProductVersionId), ct);
        var pattern = ContractNumberMask.CounterKey(product.Contract.NumberMask, product.ProductCode, signedOn).Replace("{#}", new string('·', 6), StringComparison.Ordinal);
        return new ConclusionPreview(pattern, client?.DisplayName, client?.Compliance, SnapshotBuilder.Check(application, client, signedOn, today));
    }

    public async Task<ContractBatchPreview> PreviewBatchAsync(
        IDocumentSession session, long applicationId, IReadOnlyList<ContractGroup> groups, DateOnly signedOn, DateOnly today, CancellationToken ct)
    {
        var batch = await PrepareAsync(applicationId, groups, signedOn, today, ct);
        await CheckUniqueAsync(session, batch, false, ct);
        var pattern = ContractNumberMask.CounterKey(batch.Product.Contract.NumberMask, batch.Product.ProductCode, signedOn)
            .Replace("{#}", new string('·', 6), StringComparison.Ordinal);
        return new ContractBatchPreview(pattern, batch.Contracts.Select(c => c.Schedule).ToList());
    }

    public async Task<(IReadOnlyList<Contract> Contracts, IReadOnlyList<ConcludedContractRef> References, IReadOnlyList<object> Messages)> ConcludeAsync(
        IDocumentSession session, long applicationId, IReadOnlyList<ContractGroup>? groups, DateOnly signedOn, DateOnly today,
        Actor actor, DateTimeOffset now, CancellationToken ct)
    {
        var batch = await PrepareAsync(applicationId, groups, signedOn, today, ct);
        await session.BeginTransactionAsync(ct);
        // Origination follows via the outbox. Serialize competing requests in the contracts store as well.
        await LockAsync(session, $"leasecore:application:{applicationId}", ct);
        if (await session.Query<Contract>().AnyAsync(c => c.ApplicationId == applicationId, ct))
        {
            throw new ConflictException($"По заявлению {batch.Application.Number} уже оформлены договоры.");
        }
        await CheckUniqueAsync(session, batch, true, ct);

        var contracts = new List<Contract>();
        var references = new List<ConcludedContractRef>();
        var messages = new List<object>();
        var notifications = new List<ContractConcluded>();
        var product = batch.Product;
        var key = ContractNumberMask.CounterKey(product.Contract.NumberMask, product.ProductCode, signedOn);
        foreach (var (application, snapshot, schedule) in batch.Contracts)
        {
            var number = ContractNumberMask.Render(product.Contract.NumberMask, product.ProductCode, signedOn, await NextNumberAsync(session, key, ct));
            var id = await session.NextIdAsync(ContractsModule.ContractIds, ct);
            var revisionId = await session.NextIdAsync(ContractsModule.RevisionIds, ct);
            var concluded = Contract.Conclude(id, number, snapshot, signedOn, application.OwnerUnitId, application.OwnerUnitPath, application.PartnerIds, actor, now);
            var initial = Contract.Initial(revisionId, snapshot, schedule, signedOn, actor, now);
            session.Events.StartStream<Contract>(ModuleEventStore.StreamKey(id), concluded, initial);
            ContractsLog.Concluded(logger, number, id, signedOn, application.Id);

            var first = schedule.Lines.Where(l => l.Total > 0).MinBy(l => l.Date);
            contracts.Add(Contract.Create(concluded).After(initial));
            references.Add(new ConcludedContractRef(id, number, schedule.Cost, first?.Date, first?.Total));
            notifications.Add(new ContractConcluded(
                id, number, application.Id, revisionId, signedOn, now, actor.Subject, actor.Name, snapshot.Client.Party.Id, snapshot.Terms.Currency,
                schedule.Cost, first?.Date, first?.Total, application.OwnerUnitPath, IsAdditionalContract: contracts.Count > 1));
            messages.Add(new ContractChanged(id));
            messages.Add(new RevisionSigned(id, revisionId));
        }

        if (references.Count > 1)
        {
            notifications[0] = notifications[0] with { Batch = references };
        }
        messages.AddRange(notifications);
        return (contracts, references, messages);
    }

    private async Task<PreparedBatch> PrepareAsync(long applicationId, IReadOnlyList<ContractGroup>? groups, DateOnly signedOn, DateOnly today, CancellationToken ct)
    {
        var (application, client) = await LoadApplicationAsync(applicationId, ct);
        if (SnapshotBuilder.Check(application, client, signedOn, today) is { Count: > 0 } problems)
        {
            throw application.Status == ApplicationState.Contracted
                ? new ConflictException(problems[0])
                : new DomainException(string.Join(" ", problems));
        }

        scope.EnsureWritable(application.OwnerUnitPath);
        var plan = PlannedContract.Validate(application, groups);
        var viewer = scope.RequireViewer();
        var product = await bus.InvokeAsync<ProductVersionSummary>(new GetProductVersionSummary(application.ProductVersionId), ct);
        var parties = (await bus.InvokeAsync<PartySnapshots>(
            new GetPartySnapshots(SnapshotBuilder.PartyIds(application), viewer), ct)).Parties;
        var schemas = (await bus.InvokeAsync<AssetSchemaVersions>(
            new GetAssetSchemaVersions(application.Items.Select(i => i.SchemaVersionId).Distinct().ToList()), ct)).Schemas;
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

        // Recompute the approval on the full application, then retain its approved terms in each group.
        var evaluation = await bus.InvokeAsync<ProductTermsEvaluation>(
            new EvaluateProductTerms(application.ProductVersionId, SnapshotBuilder.ToProductTerms(application, client!)), ct);
        var prepared = new List<PreparedContract>();
        foreach (var group in PlannedContract.Build(application, evaluation, plan))
        {
            var schedule = await bus.InvokeAsync<PaymentSchedule>(SnapshotBuilder.ToScheduleQuery(group.Application, product, group.Evaluation, signedOn), ct);
            var snapshot = SnapshotBuilder.Build(new ConclusionInputs(group.Application, product, parties, schemas, group.Evaluation, names), schedule, signedOn);
            prepared.Add(new PreparedContract(group.Application, snapshot, schedule));
        }

        return new PreparedBatch(application, product, schemas, prepared);
    }

    private static async Task CheckUniqueAsync(IDocumentSession session, PreparedBatch batch, bool lockValues, CancellationToken ct)
    {
        var values = new SortedDictionary<string, (CharacteristicInfo Field, JsonValue Value)>(StringComparer.Ordinal);
        foreach (var item in batch.Contracts.SelectMany(c => c.Snapshot.Items))
        {
            foreach (var field in batch.Schemas.First(s => s.SchemaVersionId == item.SchemaVersionId).Fields.Select(f => f.Characteristic).Where(f => f.IsUnique))
            {
                if (item.Values[field.Code] is JsonValue value && !values.TryAdd(Contract.CharacteristicKey(field.Code, value), (field, value)))
                {
                    throw new DomainException($"«{field.Name}» {UniqueCharacteristicsHandler.Text(value)} повторяется в заявлении.");
                }
            }
        }

        foreach (var (key, (field, value)) in values)
        {
            if (lockValues)
            {
                await LockAsync(session, $"leasecore:characteristic:{key}", ct);
            }
            if ((await UniqueCharacteristicsHandler.FindAsync(session, field.Code, value, null, ct)).Count > 0)
            {
                throw new ConflictException($"«{field.Name}» {UniqueCharacteristicsHandler.Text(value)} уже есть в действующем договоре: договор по заявлению {batch.Application.Number} не заключить.");
            }
        }
    }

    private sealed record PreparedContract(ApplicationForContract Application, RevisionSnapshot Snapshot, PaymentSchedule Schedule);
    private sealed record PreparedBatch(ApplicationForContract Application, ProductVersionSummary Product,
        IReadOnlyList<AssetSchemaInfo> Schemas, IReadOnlyList<PreparedContract> Contracts);

    private static Task<IReadOnlyList<int>> LockAsync(IDocumentSession session, string key, CancellationToken ct) =>
        session.QueryAsync<int>("select 1 from pg_advisory_xact_lock(hashtextextended(?, 0))", ct, key);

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
