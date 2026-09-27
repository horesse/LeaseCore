using System.Text.Json.Nodes;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Contracts.Conclusion;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Persistence;
using LeaseCore.Contracts.Schedules;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Parties.Contracts;
using LeaseCore.Products.Contracts;
using LeaseCore.Reference.Contracts;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Masking;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using Wolverine;
using Wolverine.EntityFrameworkCore;

namespace LeaseCore.Contracts.Revisions;

/// <summary>
/// CTR-6: a save of the draft form. A part left <c>null</c> keeps what the latest version has; a part the kind may not
/// change is refused if it differs from the previous revision (CTR-3).
/// </summary>
/// <param name="Basis">The ground of the agreement; required to terminate.</param>
/// <param name="Terms">Restructuring only.</param>
/// <param name="Items">Item replacement only: the new characteristic values of each item.</param>
/// <param name="Participants">Participants change only: the whole new list.</param>
/// <param name="RefreshClient">Change of details only: take the client's details from its card as it is now.</param>
public sealed record DraftInput(
    DateOnly SignedOn,
    DateOnly EffectiveFrom,
    string? Basis,
    DraftTermsInput? Terms = null,
    IReadOnlyList<DraftItemInput>? Items = null,
    IReadOnlyList<DraftParticipantInput>? Participants = null,
    bool RefreshClient = false);

/// <param name="Rates">Annual rate per item, percent, in the order of the items.</param>
/// <param name="ManualPrincipal">SCH-7: an individual schedule, the reimbursement of each payment from the effective date; <c>null</c> calculates it.</param>
public sealed record DraftTermsInput(
    int TermMonths,
    ScheduleType ScheduleType,
    int PaymentDay,
    decimal BuyoutPercent,
    IReadOnlyList<decimal>? SeasonalCoefficients,
    IReadOnlyList<decimal> Rates,
    IReadOnlyList<ManualPrincipal>? ManualPrincipal = null);

/// <param name="Values">Characteristic values by code; a sensitive value sent back masked keeps the stored one.</param>
public sealed record DraftItemInput(int Index, JsonObject Values);

/// <param name="Role"><c>Guarantor</c>, <c>CoLessee</c> or <c>Agent</c>.</param>
public sealed record DraftParticipantInput(string Role, long PartyId);

/// <summary>A draft with what its page needs.</summary>
public sealed record DraftState(Contract Contract, Revision Base, RevisionDraft Draft, IReadOnlyList<RevisionDraftVersion> Versions)
{
    public RevisionDraftVersion Latest => Versions.MaxBy(v => v.Number)!;

    public DraftPayload BasePayload => RevisionDrafting.PayloadOf(Base);
}

/// <summary>
/// CTR-3, CTR-4, CTR-6, SCH-4: supplementary agreements. A draft of a kind is opened from the latest signed revision;
/// each save rebuilds the full snapshot and the schedule from the form and stores them as a version; the fields the
/// kind may not change are refused; a rollback saves an old version as a new one; signing makes the revision and
/// tells Billing (<see cref="RevisionSigned"/>) and the register (<see cref="ContractChanged"/>) through the outbox.
/// Parties, schemas and dictionary names are read with the caller's visibility, on the signing date.
/// </summary>
public sealed class RevisionDrafting(IDbContextOutbox<ContractsDbContext> outbox, IMessageBus bus, UnitScope scope, ILogger<RevisionDrafting> logger)
{
    private static readonly Dictionary<string, string> RoleNames = new(StringComparer.Ordinal)
    {
        ["Guarantor"] = "Поручитель",
        ["CoLessee"] = "Солизингополучатель",
        ["Agent"] = "Агент",
    };

    private ContractsDbContext Db => outbox.DbContext;

    public static DraftPayload PayloadOf(Revision revision)
    {
        ArgumentNullException.ThrowIfNull(revision);
        return new DraftPayload(revision.SignedOn, revision.EffectiveFrom, revision.Basis, revision.Snapshot, revision.Schedule);
    }

    /// <returns><c>null</c> when the contract is not visible; a state with no draft is not returned.</returns>
    public async Task<DraftState?> FindAsync(long contractId, CancellationToken ct)
    {
        var contract = await Db.Contracts.SingleOrDefaultAsync(c => c.Id == contractId, ct);
        if (contract is null)
        {
            return null;
        }

        var draft = await Db.RevisionDrafts.SingleOrDefaultAsync(d => d.ContractId == contractId && d.Status == DraftStatus.Open, ct);
        if (draft is null)
        {
            return null;
        }

        var @base = await Db.Revisions.AsNoTracking().SingleAsync(r => r.Id == draft.BaseRevisionId, ct);
        var versions = await Db.RevisionDraftVersions.AsNoTracking().Where(v => v.DraftId == draft.Id).OrderBy(v => v.Number).ToListAsync(ct);
        return new DraftState(contract, @base, draft, versions);
    }

    public async Task<DraftState> RequireAsync(long contractId, CancellationToken ct)
    {
        _ = await Db.Contracts.AsNoTracking().SingleOrDefaultAsync(c => c.Id == contractId, ct) ?? throw new NotFoundException($"Договор {contractId} не найден.");
        return await FindAsync(contractId, ct) ?? throw new NotFoundException("У договора нет черновика допсоглашения.");
    }

    /// <summary>CTR-6: opens the contract's only draft; its first version is the revision it is made from, with today's dates.</summary>
    public async Task<DraftState> OpenAsync(long contractId, RevisionKind kind, Actor actor, DateTimeOffset now, DateOnly today, CancellationToken ct)
    {
        var contract = await Db.Contracts.SingleOrDefaultAsync(c => c.Id == contractId, ct) ?? throw new NotFoundException($"Договор {contractId} не найден.");
        if (await Db.RevisionDrafts.AnyAsync(d => d.ContractId == contractId && d.Status == DraftStatus.Open, ct))
        {
            throw new ConflictException($"У договора {contract.Number} уже есть черновик допсоглашения: у договора он может быть только один.");
        }

        var revisions = await Db.Revisions.AsNoTracking().Where(r => r.ContractId == contractId).ToListAsync(ct);
        var @base = RevisionTimeline.Latest(revisions);
        var draft = RevisionDraft.Open(contract, @base, kind, revisions.Max(r => r.Number) + 1, actor, now);
        var effectiveFrom = today < @base.EffectiveFrom ? @base.EffectiveFrom : today;
        // SCH-7: a new restructuring starts from the calculated schedule, a manual one of the base does not fit its dates.
        var start = PayloadOf(@base) with { SignedOn = today, EffectiveFrom = effectiveFrom, Basis = null };
        if (kind == RevisionKind.Restructuring)
        {
            start = start with { Snapshot = start.Snapshot with { Terms = start.Snapshot.Terms with { ManualPrincipal = null } } };
        }

        var payload = await RebuildAsync(draft, @base, start, ct);

        await using var transaction = await Db.Database.BeginTransactionAsync(ct);
        try
        {
            Db.RevisionDrafts.Add(draft);
            await Db.SaveChangesAsync(ct);
            Db.RevisionDraftVersions.Add(draft.Save(payload, actor, now));
            await Db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new ConflictException($"У договора {contract.Number} уже есть черновик допсоглашения: у договора он может быть только один.");
        }

        return (await FindAsync(contractId, ct))!;
    }

    /// <summary>CTR-6: every save is a new version, validated against the kind (CTR-3) and the dates (CTR-4).</summary>
    public async Task<DraftState> SaveAsync(long contractId, DraftInput input, int? expectedVersion, Actor actor, DateTimeOffset now, DateOnly today, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(input);
        var state = await RequireAsync(contractId, ct);
        if (expectedVersion is { } expected)
        {
            state.Draft.EnsureVersion(expected);
        }

        var payload = await ApplyAsync(state, input, today, ct);
        Db.RevisionDraftVersions.Add(state.Draft.Save(payload, actor, now));
        await SaveVersionAsync(ct);
        return await RequireAsync(contractId, ct);
    }

    /// <summary>CTR-6: the payload of version <paramref name="number"/> becomes the latest version; nothing is lost.</summary>
    public async Task<DraftState> RollbackAsync(long contractId, int number, int? expectedVersion, Actor actor, DateTimeOffset now, CancellationToken ct)
    {
        var state = await RequireAsync(contractId, ct);
        if (expectedVersion is { } expected)
        {
            state.Draft.EnsureVersion(expected);
        }

        var version = state.Versions.SingleOrDefault(v => v.Number == number) ?? throw new NotFoundException($"Версии {number} у черновика нет.");
        Db.RevisionDraftVersions.Add(state.Draft.Save(version.Payload, actor, now, number));
        await SaveVersionAsync(ct);
        return await RequireAsync(contractId, ct);
    }

    public async Task DiscardAsync(long contractId, DateTimeOffset now, CancellationToken ct)
    {
        var state = await RequireAsync(contractId, ct);
        state.Draft.Discard(now);
        await Db.SaveChangesAsync(ct);
    }

    /// <summary>CTR-3, CTR-4: signs the latest version as a new revision; a termination also terminates the contract (CTR-7).</summary>
    public async Task<Contract> SignAsync(long contractId, int? expectedVersion, Actor actor, DateTimeOffset now, DateOnly today, CancellationToken ct)
    {
        var state = await RequireAsync(contractId, ct);
        if (expectedVersion is { } expected)
        {
            state.Draft.EnsureVersion(expected);
        }

        if (Problems(state, today) is { Count: > 0 } problems)
        {
            throw new DomainException($"Допсоглашение не подписать. {string.Join(" ", problems)}");
        }

        // SCH-6: a revision the system signed after the draft was opened would be lost by signing the draft over it.
        var latest = RevisionTimeline.Latest(await Db.Revisions.AsNoTracking().Where(r => r.ContractId == contractId).ToListAsync(ct));
        if (latest.Id != state.Base.Id)
        {
            throw new ConflictException(
                $"После открытия черновика подписана редакция {latest.Number} ({RevisionKinds.Name(latest.Kind)}). Удалите черновик и откройте новый: он возьмёт её условия.");
        }

        var payload = state.Latest.Payload;
        var contract = state.Contract;
        await using var transaction = await Db.Database.BeginTransactionAsync(ct);
        var revision = Revision.Supplementary(state.Draft, payload, actor, now);
        Db.Revisions.Add(revision);
        await Db.SaveChangesAsync(ct);
        state.Draft.Signed(revision.Id, now);
        contract.Follow(revision, actor, now, today);
        await outbox.PublishAsync(new RevisionSigned(contract.Id, revision.Id));
        await outbox.PublishAsync(new ContractChanged(contract.Id));
        await outbox.SaveChangesAndFlushMessagesAsync(ct);
        ContractsLog.RevisionSigned(logger, contract.Number, contract.Id, revision.Number, revision.Kind.ToString(), revision.EffectiveFrom);
        return contract;
    }

    /// <summary>Why the latest version cannot be signed today; empty when it can.</summary>
    public static IReadOnlyList<string> Problems(DraftState state, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(state);
        var payload = state.Latest.Payload;
        var problems = DateErrors(state.Draft, state.Contract, state.Base, payload, today).SelectMany(e => e.Value).ToList();
        var changes = RevisionDiff.Compare(state.BasePayload, payload);
        if (RevisionKinds.RequiresChange(state.Draft.Kind) && !changes.Any(c => c.Group != FieldGroup.Revision))
        {
            problems.Add(state.Draft.Kind == RevisionKind.Details
                ? "Реквизиты клиента не изменились: обновите карточку клиента и возьмите реквизиты из неё."
                : $"«{RevisionKinds.Name(state.Draft.Kind)}» ничего не меняет в договоре.");
        }

        return problems;
    }

    /// <summary>CTR-4 rules of the dates: none in the future except the effective date, none before the contract or the previous revision.</summary>
    public static Dictionary<string, string[]> DateErrors(RevisionDraft draft, Contract contract, Revision @base, DraftPayload payload, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(contract);
        ArgumentNullException.ThrowIfNull(@base);
        ArgumentNullException.ThrowIfNull(payload);
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (payload.SignedOn > today)
        {
            errors["signedOn"] = ["Дата подписания не может быть в будущем."];
        }
        else if (payload.SignedOn < @base.SignedOn)
        {
            errors["signedOn"] = [$"Дата подписания не может быть раньше подписания редакции {@base.Number} ({@base.SignedOn:dd.MM.yyyy})."];
        }

        if (payload.EffectiveFrom < @base.EffectiveFrom)
        {
            errors["effectiveFrom"] = [$"Редакция не может действовать раньше редакции {@base.Number} (с {@base.EffectiveFrom:dd.MM.yyyy})."];
        }
        else if (payload.EffectiveFrom < contract.SignedOn)
        {
            errors["effectiveFrom"] = [$"Редакция не может действовать раньше договора ({contract.SignedOn:dd.MM.yyyy})."];
        }
        else if (draft.Kind == RevisionKind.Termination && payload.EffectiveFrom > today)
        {
            errors["effectiveFrom"] = ["Расторжение оформляется датой не позже сегодняшней."];
        }

        if (draft.Kind == RevisionKind.Termination && string.IsNullOrWhiteSpace(payload.Basis))
        {
            errors["basis"] = ["Укажите причину расторжения."];
        }

        return errors;
    }

    private async Task SaveVersionAsync(CancellationToken ct)
    {
        try
        {
            await Db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException("Черновик уже сохранили. Обновите страницу.");
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new ConflictException("Черновик уже сохранили. Обновите страницу.");
        }
    }

    /// <summary>The form on top of the latest version, with the other modules' data re-read on the signing date.</summary>
    private async Task<DraftPayload> ApplyAsync(DraftState state, DraftInput input, DateOnly today, CancellationToken ct)
    {
        var editable = RevisionKinds.Editable(state.Draft.Kind);
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var snapshot = state.Latest.Payload.Snapshot;
        var dictionaries = snapshot.Dictionaries.ToList();

        if (input.Terms is { } terms)
        {
            snapshot = ApplyTerms(snapshot, terms, errors);
        }

        if (input.Items is { Count: > 0 } items)
        {
            snapshot = await ApplyItemsAsync(snapshot, items, input.SignedOn, state.Contract.Id, dictionaries, errors, ct);
        }

        if (input.Participants is { } participants)
        {
            snapshot = snapshot with { Participants = await ParticipantsAsync(participants, input.SignedOn, dictionaries, errors, ct) };
        }

        if (input.RefreshClient)
        {
            var client = (await CardsAsync([snapshot.Client.Party.Id], input.SignedOn, dictionaries, ct)).SingleOrDefault()
                ?? throw new DomainException("Карточка клиента не найдена или недоступна.");
            snapshot = snapshot with { Client = client };
        }

        var payload = new DraftPayload(
            input.SignedOn, input.EffectiveFrom, string.IsNullOrWhiteSpace(input.Basis) ? null : input.Basis.Trim(), snapshot with { Dictionaries = dictionaries }, state.Base.Schedule);
        foreach (var (path, messages) in DateErrors(state.Draft, state.Contract, state.Base, payload, today))
        {
            errors[path] = messages;
        }

        // CTR-3: a field outside the kind's groups must stay as the previous revision has it.
        foreach (var change in RevisionDiff.Compare(state.BasePayload, payload).Where(c => c.Group != FieldGroup.Revision && !editable.Contains(c.Group)))
        {
            errors[change.Path] = [$"«{RevisionKinds.Name(state.Draft.Kind)}» не меняет поле «{change.Label}»."];
        }

        if (errors.Count > 0)
        {
            throw new DomainValidationException("Черновик не сохранён: проверьте поля.", errors);
        }

        return await RebuildAsync(state.Draft, state.Base, payload, ct);
    }

    /// <summary>SCH-4: the schedule of the payload from the base revision's schedule, the kind and the effective date.</summary>
    private async Task<DraftPayload> RebuildAsync(RevisionDraft draft, Revision @base, DraftPayload payload, CancellationToken ct)
    {
        var snapshot = payload.Snapshot;
        var terms = snapshot.Terms;
        var start = @base.Schedule.Lines.Min(l => l.PlannedDate);
        var months = ((payload.EffectiveFrom.Year - start.Year) * 12) + payload.EffectiveFrom.Month - start.Month + terms.TermMonths + 1;
        var calendar = await WorkingCalendar.LoadAsync(bus, start, months, ct);
        var schedule = RevisionSchedule.Rebuild(
            @base.Schedule,
            draft.Kind,
            payload.EffectiveFrom,
            snapshot.Items.Select(i => i.Cost).ToList(),
            new RestructuringTerms(terms.ScheduleType, terms.TermMonths, terms.PaymentDay, terms.BuyoutPercent, terms.SeasonalCoefficients, snapshot.Items.Select(i => i.Rate.Value ?? 0m).ToList()),
            terms.VatPercent,
            calendar);
        if (draft.Kind == RevisionKind.Restructuring && terms.ManualPrincipal is { } manual)
        {
            schedule = IndividualSchedule.Apply(schedule, payload.EffectiveFrom, manual, terms.VatPercent);
        }

        return payload with { Schedule = schedule };
    }

    private static RevisionSnapshot ApplyTerms(RevisionSnapshot snapshot, DraftTermsInput input, Dictionary<string, string[]> errors)
    {
        if (input.TermMonths is < 1 or > ScheduleCalculator.MaxTermMonths)
        {
            errors["terms.termMonths"] = [$"Срок: от 1 до {ScheduleCalculator.MaxTermMonths} мес."];
        }

        if (!Enum.IsDefined(input.ScheduleType))
        {
            errors["terms.scheduleType"] = ["Выберите тип графика."];
        }

        if (input.PaymentDay is < 1 or > 31)
        {
            errors["terms.paymentDay"] = ["День платежа: от 1 до 31."];
        }

        if (input.BuyoutPercent is < 0 or > 100)
        {
            errors["terms.buyoutPercent"] = ["Выкупная стоимость: от 0 до 100 %."];
        }

        var seasonal = input.ScheduleType == ScheduleType.Seasonal ? input.SeasonalCoefficients ?? snapshot.Terms.SeasonalCoefficients : null;
        if (input.ScheduleType == ScheduleType.Seasonal && (seasonal is not { Count: 12 } || seasonal.Any(c => c is < 0 or > 100) || seasonal.Sum() <= 0))
        {
            errors["terms.seasonalCoefficients"] = ["Сезонный график: 12 коэффициентов от 0 до 100, хотя бы один больше нуля."];
        }

        if (input.Rates.Count != snapshot.Items.Count)
        {
            errors["terms.rates"] = ["Ставка задаётся для каждого предмета."];
            return snapshot;
        }

        for (var i = 0; i < input.Rates.Count; i++)
        {
            if (input.Rates[i] is < 0 or > 100)
            {
                errors[$"items[{i}].rate"] = ["Ставка: от 0 до 100 % годовых."];
            }
        }

        return snapshot with
        {
            Terms = snapshot.Terms with
            {
                TermMonths = input.TermMonths,
                ScheduleType = input.ScheduleType,
                PaymentDay = input.PaymentDay,
                BuyoutPercent = input.BuyoutPercent,
                SeasonalCoefficients = seasonal,
                ManualPrincipal = input.ManualPrincipal is { Count: > 0 } manual ? manual.OrderBy(m => m.Number).ToList() : null,
            },

            // FRM-8: a rate the agreement sets has no product formula behind it.
            Items = snapshot.Items
                .Select((item, i) => item.Rate.Value == input.Rates[i] ? item : item with { Rate = new EvaluatedFormula(item.Rate.Code, null, input.Rates[i], null) })
                .ToList(),
        };
    }

    /// <summary>CHR-4: new values are checked against the item's schema on the signing date; names of dictionary values are taken on it.</summary>
    private async Task<RevisionSnapshot> ApplyItemsAsync(
        RevisionSnapshot snapshot, IReadOnlyList<DraftItemInput> inputs, DateOnly on, long contractId, List<DictionaryValue> dictionaries,
        Dictionary<string, string[]> errors, CancellationToken ct)
    {
        var schemas = (await bus.InvokeAsync<AssetSchemaVersions>(new GetAssetSchemaVersions(snapshot.Items.Select(i => i.SchemaVersionId).Distinct().ToList()), ct))
            .Schemas.Where(s => s.SchemaVersionId is not null).ToDictionary(s => s.SchemaVersionId!.Value);
        var names = await NamesAsync(schemas.Values.SelectMany(s => s.Fields).Select(f => f.Characteristic.DictionaryCode).OfType<string>(), on, ct);
        var items = snapshot.Items.ToList();
        foreach (var input in inputs)
        {
            var index = items.FindIndex(i => i.Index == input.Index);
            if (index < 0 || !schemas.TryGetValue(items[index].SchemaVersionId, out var schema))
            {
                errors[$"items[{input.Index}]"] = ["Предмет не найден в договоре."];
                continue;
            }

            var item = items[index];
            var values = (JsonObject)input.Values.DeepClone();
            foreach (var sensitive in item.Characteristics.Where(c => c.Sensitive && values[c.Code]?.GetValueKind() == System.Text.Json.JsonValueKind.String && values[c.Code]!.GetValue<string>() == Mask.Hidden))
            {
                values[sensitive.Code] = item.Values[sensitive.Code]?.DeepClone();
            }

            var validation = await bus.InvokeAsync<AssetValuesValidation>(new ValidateAssetValues(item.SchemaVersionId, on, values, contractId), ct);
            foreach (var error in validation.Errors)
            {
                errors[$"items[{item.Index}].{error.Code}"] = [error.Message];
            }

            // CHR-6, CHR-8: computed values are recomputed, hidden ones dropped.
            values = validation.Values ?? values;

            var characteristics = schema.Fields
                .OrderBy(f => f.Order)
                .Select(f => f.Characteristic)
                .Select(c =>
                {
                    var value = values[c.Code]?.DeepClone();
                    return new CharacteristicValue(c.Code, c.Name, c.Type.ToString(), c.Unit, c.DictionaryCode, value, Display(c, value, names, dictionaries), c.IsSensitive);
                })
                .ToList();
            items[index] = item with { Characteristics = characteristics, Values = values };
        }

        return snapshot with { Items = items };
    }

    private async Task<IReadOnlyList<ParticipantCard>> ParticipantsAsync(
        IReadOnlyList<DraftParticipantInput> inputs, DateOnly on, List<DictionaryValue> dictionaries, Dictionary<string, string[]> errors, CancellationToken ct)
    {
        for (var i = 0; i < inputs.Count; i++)
        {
            if (!RoleNames.ContainsKey(inputs[i].Role))
            {
                errors[$"participants[{i}].role"] = ["Роль участника: поручитель, солизингополучатель или агент."];
            }
        }

        if (inputs.GroupBy(p => (p.Role, p.PartyId)).Any(g => g.Count() > 1))
        {
            errors["participants"] = ["Одно лицо указано в одной роли дважды."];
        }

        var cards = (await CardsAsync(inputs.Select(p => p.PartyId).Distinct().ToList(), on, dictionaries, ct)).ToDictionary(c => c.Party.Id);
        var result = new List<ParticipantCard>();
        for (var i = 0; i < inputs.Count; i++)
        {
            if (!cards.TryGetValue(inputs[i].PartyId, out var card))
            {
                errors[$"participants[{i}].partyId"] = ["Лицо не найдено или недоступно."];
                continue;
            }

            result.Add(new ParticipantCard(inputs[i].Role, RoleNames.GetValueOrDefault(inputs[i].Role, inputs[i].Role), card));
        }

        return result;
    }

    /// <summary>CTR-1: parties as they are now, with the names of their legal form and document type on <paramref name="on"/>.</summary>
    private async Task<IReadOnlyList<PartyCard>> CardsAsync(IReadOnlyList<long> ids, DateOnly on, List<DictionaryValue> dictionaries, CancellationToken ct)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        var parties = (await bus.InvokeAsync<PartySnapshots>(new GetPartySnapshots(ids, scope.RequireViewer()), ct)).Parties;
        var names = await NamesAsync([SnapshotBuilder.LegalForms, SnapshotBuilder.DocumentTypes], on, ct);
        return parties
            .Select(p => new PartyCard(
                p,
                p.Organization is { } organization ? Name(names, SnapshotBuilder.LegalForms, organization.LegalForm, dictionaries) : null,
                p.Person is { } person ? Name(names, SnapshotBuilder.DocumentTypes, person.DocumentType, dictionaries) : null))
            .ToList();
    }

    private async Task<DictionaryNames> NamesAsync(IEnumerable<string> codes, DateOnly on, CancellationToken ct)
    {
        var entries = new Dictionary<string, IReadOnlyList<DictionaryEntryRef>>(StringComparer.Ordinal);
        foreach (var code in codes.Distinct(StringComparer.Ordinal))
        {
            entries[code] = (await bus.InvokeAsync<ActiveDictionaryEntries>(new GetActiveDictionaryEntries(code, on), ct)).Entries;
        }

        return new DictionaryNames(on, entries);
    }

    /// <summary>The name on the date, recorded among the dictionary values the revision uses (CTR-1).</summary>
    private static string? Name(DictionaryNames names, string dictionaryCode, string code, List<DictionaryValue> used)
    {
        var name = names.Find(dictionaryCode, code);
        used.RemoveAll(u => u.DictionaryCode == dictionaryCode && u.Code == code);
        used.Add(new DictionaryValue(dictionaryCode, code, name, names.Date));
        return name;
    }

    private static string? Display(CharacteristicInfo characteristic, JsonNode? value, DictionaryNames names, List<DictionaryValue> used)
    {
        if (characteristic.DictionaryCode is not { } dictionary || value is null)
        {
            return null;
        }

        var codes = value switch
        {
            JsonValue single when single.GetValueKind() == System.Text.Json.JsonValueKind.String => [single.GetValue<string>()],
            JsonArray many => many.OfType<JsonValue>().Where(v => v.GetValueKind() == System.Text.Json.JsonValueKind.String).Select(v => v.GetValue<string>()).ToList(),
            _ => [],
        };
        return codes.Count == 0 ? null : string.Join(", ", codes.Select(code => Name(names, dictionary, code, used) ?? code));
    }
}
