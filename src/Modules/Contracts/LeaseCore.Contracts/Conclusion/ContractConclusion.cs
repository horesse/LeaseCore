using System.Text.Json;
using System.Text.Json.Nodes;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Contracts.Characteristics;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Persistence;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Origination.Contracts;
using LeaseCore.Parties.Contracts;
using LeaseCore.Products.Contracts;
using LeaseCore.Reference.Contracts;
using LeaseCore.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using Wolverine;
using Wolverine.EntityFrameworkCore;

namespace LeaseCore.Contracts.Conclusion;

/// <summary>What the conclusion dialog shows before the contract exists.</summary>
/// <param name="NumberPattern">CTR-2: the number with the counter hidden, e.g. <c>AGRO-2026-······</c>.</param>
/// <param name="Problems">Why the contract cannot be concluded now; empty when it can.</param>
public sealed record ConclusionPreview(string NumberPattern, string? ClientName, [property: SharedKernel.Masking.Sensitive] ClientComplianceStatus? ClientCompliance, IReadOnlyList<string> Problems);

/// <summary>
/// CTR-1: concludes a contract from an approved application. First everything is read from the other modules with the
/// caller's visibility (ORG-4): the application, its product version, the parties, the schemas and dictionary names
/// on the signing date; the product recomputes the formulas (FRM-8) and the schedule is built (SCH-1–3). Then one
/// transaction takes the number (CTR-2), saves the contract with its first revision and puts
/// <see cref="ContractConcluded"/> into the outbox, which marks the application «договор заключён», and
/// <see cref="RevisionSigned"/>, from which Billing opens the contract account (PAY-1).
/// </summary>
public sealed class ContractConclusion(IMessageBus bus, UnitScope scope, IDbContextOutbox<ContractsDbContext> outbox, ILogger<ContractConclusion> logger)
{
    public async Task<ConclusionPreview> PreviewAsync(long applicationId, DateOnly signedOn, DateOnly today, CancellationToken ct)
    {
        var (application, client) = await LoadApplicationAsync(applicationId, ct);
        var product = await bus.InvokeAsync<ProductVersionSummary>(new GetProductVersionSummary(application.ProductVersionId), ct);
        var pattern = ContractNumberMask.CounterKey(product.Contract.NumberMask, product.ProductCode, signedOn).Replace("{#}", new string('·', 6), StringComparison.Ordinal);
        return new ConclusionPreview(pattern, client?.DisplayName, client?.Compliance, SnapshotBuilder.Check(application, client, signedOn, today));
    }

    public async Task<Contract> ConcludeAsync(long applicationId, DateOnly signedOn, DateOnly today, Actor actor, DateTimeOffset now, CancellationToken ct)
    {
        var (application, client) = await LoadApplicationAsync(applicationId, ct);
        if (SnapshotBuilder.Check(application, client, signedOn, today) is { Count: > 0 } problems)
        {
            throw application.Status == ApplicationState.Contracted
                ? new ConflictException(problems[0])
                : new DomainException(string.Join(" ", problems));
        }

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
                    && (await UniqueCharacteristicsHandler.FindAsync(outbox.DbContext, field.Characteristic.Code, Text(value), null, ct)).Count > 0)
                {
                    throw new ConflictException($"«{field.Characteristic.Name}» {Text(value)} уже есть в действующем договоре: договор по заявлению {application.Number} не заключить.");
                }
            }
        }

        // ORG-3: the contract belongs to the unit of the application, not of whoever concludes it.
        var db = outbox.DbContext;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            var key = ContractNumberMask.CounterKey(product.Contract.NumberMask, product.ProductCode, signedOn);
            var number = ContractNumberMask.Render(product.Contract.NumberMask, product.ProductCode, signedOn, await db.NextNumberAsync(key, ct));
            var contract = Contract.Conclude(number, snapshot, signedOn, application.OwnerUnitId, new LTree(application.OwnerUnitPath), application.PartnerIds, actor, now);
            db.Contracts.Add(contract);
            await db.SaveChangesAsync(ct);

            var revision = Revision.Initial(contract, snapshot, schedule, signedOn, actor, now);
            db.Revisions.Add(revision);
            await db.SaveChangesAsync(ct);

            // Persisted in this transaction and sent after it commits.
            await outbox.PublishAsync(new ContractChanged(contract.Id));
            await outbox.PublishAsync(new ContractConcluded(contract.Id, number, application.Id, revision.Id, signedOn, now, actor.Subject, actor.Name));
            await outbox.PublishAsync(new RevisionSigned(contract.Id, revision.Id));
            await outbox.SaveChangesAndFlushMessagesAsync(ct);
            ContractsLog.Concluded(logger, number, contract.Id, signedOn, application.Id);
            return contract;
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "ix_contracts_application_id" })
        {
            throw new ConflictException($"По заявлению {application.Number} договор уже заключён.");
        }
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

    private static string Text(JsonValue value) => value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : value.ToJsonString();
}
