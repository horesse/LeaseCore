using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using JasperFx;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain.Events;
using LeaseCore.Infrastructure.EventSourcing;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Parties.Contracts;
using LeaseCore.Products.Contracts;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;

namespace LeaseCore.Contracts.Domain;

/// <summary>CTR-7 lifecycle: signed → in force (the asset is handed over) → completed / terminated / bought out.</summary>
public enum ContractStatus
{
    Signed = 1,
    Active,
    Completed,
    Terminated,
    BoughtOut,
}

/// <summary>One step of the contract's life: the status, its business date, who recorded it and when.</summary>
/// <param name="On">The business date of the step: signing, handover, completion.</param>
public sealed record ContractStatusChange(ContractStatus Status, DateOnly On, DateTimeOffset At, string? By, string? ByName, string? Comment);

/// <summary>Who does something, from the token; <see cref="System"/> for the system's own steps (SCH-6).</summary>
public sealed record Actor(string? Subject, string? Name)
{
    public static readonly Actor System = new(null, "Система");
}

/// <summary>A signed revision as the contract lists it; the snapshot and the schedule are in its <see cref="Revision"/> document.</summary>
public sealed record RevisionHeader(
    long Id, int Number, RevisionKind Kind, DateOnly SignedOn, DateTimeOffset SignedAt, DateOnly EffectiveFrom, string? SignedByName, string? Basis)
    : IRevisionDates;

/// <summary>
/// A leasing contract (CTR-*), an event-sourced aggregate (docs/marten.md): the stream of its events is the truth and
/// this is their fold, kept as an inline snapshot that the register and the card read. Concluded from an approved
/// application (CTR-1) under a gapless number (CTR-2); its legal content lives in <see cref="Revision"/>s, the first of
/// which is signed at conclusion. The contract keeps what lists and the lifecycle need (CTR-7), the open draft of a
/// supplementary agreement (CTR-6), and the client's compliance status as a field of its own: it follows the client's
/// decisions (PER-6) and is not a step of the lifecycle. Owned by the unit of the application (ORG-3) and seen by the
/// partners of the application (ORG-8).
/// <para>
/// The methods that change it are deciders: they check the rules and return the events, they never mutate;
/// <c>Apply</c> evolves the state by an event.
/// </para>
/// </summary>
[VisibleWith(Permissions.ContractRead)]
public sealed class Contract : IAuditedStream
{
    [Identity]
    public string StreamKey { get; set; } = null!;

    /// <summary>Marten's version of the stream. Not the lock of the card (<see cref="DocumentVersion"/>).</summary>
    public long Version { get; set; }

    public long Id { get; set; }

    /// <summary>CTR-2: «AGRO-2026-000017».</summary>
    public string Number { get; set; } = null!;

    public long ApplicationId { get; set; }

    public string ApplicationNumber { get; set; } = null!;

    public long ProductId { get; set; }

    public long ProductVersionId { get; set; }

    /// <summary>Denormalized from the first revision for the register: as it was at conclusion.</summary>
    public string ProductName { get; set; } = null!;

    public int ProductVersionNumber { get; set; }

    public long ClientId { get; set; }

    public string ClientName { get; set; } = null!;

    public string Currency { get; set; } = null!;

    public bool BynSettlement { get; set; }

    /// <summary>Cost of all items in <see cref="Currency"/>.</summary>
    public decimal Cost { get; set; }

    /// <summary>Cost less the advance.</summary>
    public decimal Financed { get; set; }

    public int TermMonths { get; set; }

    /// <summary>The contract date: the signing date of the first revision.</summary>
    public DateOnly SignedOn { get; set; }

    public ContractStatus Status { get; set; }

    /// <summary>CTR-7: the asset was handed over and the contract came into force.</summary>
    public DateOnly? ActivatedOn { get; set; }

    /// <summary>CTR-7: completed, terminated or bought out on this date.</summary>
    public DateOnly? ClosedOn { get; set; }

    /// <summary>CTR-7, PER-6: the client's compliance status, kept up to date by <see cref="ClientComplianceChanged"/>.</summary>
    public ClientComplianceStatus Compliance { get; set; }

    public DateTimeOffset ComplianceChangedAt { get; set; }

    /// <summary>Grows with every change of the status or the revisions; the client may send it back as <c>If-Match</c>.</summary>
    public int DocumentVersion { get; set; }

    public List<ContractStatusChange> History { get; set; } = [];

    /// <summary>The signed revisions, in the order they were signed.</summary>
    public List<RevisionHeader> Revisions { get; set; } = [];

    /// <summary>CTR-6: the open draft of a supplementary agreement.</summary>
    public OpenDraft? Draft { get; set; }

    /// <summary>
    /// CHR-7: <c>code=value</c> of every characteristic of the latest revision, so a unique value (a VIN) is found among
    /// the open contracts by an indexed lookup.
    /// </summary>
    public string[] Characteristics { get; set; } = [];

    public DateTimeOffset ConcludedAt { get; set; }

    public string? ConcludedBy { get; set; }

    public string? ConcludedByName { get; set; }

    /// <summary>ORG-8: the partners of the application (suppliers, agents), and agents that joined by agreement.</summary>
    public long[] PartnerIds { get; set; } = [];

    public long OwnerUnitId { get; set; }

    public string OwnerUnitPath { get; set; } = null!;

    public string[] Audience { get; set; } = [];

    [JsonIgnore]
    public bool IsClosed => Status is ContractStatus.Completed or ContractStatus.Terminated or ContractStatus.BoughtOut;

    /// <summary>CHR-7: the key of a characteristic value in <see cref="Characteristics"/>; the value as <c>jsonb ->></c> gives it.</summary>
    public static string CharacteristicKey(string code, JsonNode value) =>
        $"{code}={(value is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : value.ToJsonString())}";

    // ---- Deciders.

    /// <summary>CTR-1: a signed contract from an application; its first revision is signed with it (<see cref="Initial"/>).</summary>
    public static Concluded Conclude(
        long id, string number, RevisionSnapshot snapshot, DateOnly signedOn, long ownerUnitId, string ownerUnitPath, IReadOnlyList<long> partnerIds,
        Actor actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(partnerIds);
        return new Concluded(
            id,
            number,
            snapshot.Application.Id,
            snapshot.Application.Number,
            snapshot.Product.Id,
            snapshot.Product.VersionId,
            snapshot.Product.Name,
            snapshot.Product.VersionNumber,
            snapshot.Client.Party.Id,
            snapshot.Client.Party.DisplayName,
            snapshot.Terms.Currency,
            snapshot.Items.Sum(i => i.Cost),
            snapshot.Financed,
            snapshot.Terms.TermMonths,
            signedOn,
            snapshot.Client.Party.Compliance,
            partnerIds.Distinct().Order().ToList(),
            ownerUnitId,
            ownerUnitPath,
            actor,
            now);
    }

    /// <summary>CTR-1: the first revision, effective from the signing date.</summary>
    public static RevisionRecorded Initial(long revisionId, RevisionSnapshot snapshot, PaymentSchedule schedule, DateOnly signedOn, Actor actor, DateTimeOffset now) =>
        new(revisionId, 1, RevisionKind.Initial, signedOn, signedOn, snapshot, schedule, null, null, actor, now);

    /// <summary>The optimistic lock. <paramref name="expected"/> is the version the client read.</summary>
    public void EnsureVersion(int expected)
    {
        if (expected != DocumentVersion)
        {
            throw new ConflictException($"Договор {Number} уже изменили (версия {DocumentVersion}, у вас {expected}). Обновите страницу.");
        }
    }

    /// <summary>CTR-7: the asset is handed over to the client; the contract is in force from <paramref name="on"/>.</summary>
    public StatusMoved Activate(DateOnly on, string? comment, Actor actor, DateTimeOffset now, DateOnly today)
    {
        EnsureDate(on, today);
        return Move(ContractStatus.Active, [ContractStatus.Signed], on, comment, actor, now);
    }

    /// <summary>CTR-7: every payment is made and the asset stays with the client under the contract.</summary>
    public StatusMoved Complete(DateOnly on, string? comment, Actor actor, DateTimeOffset now, DateOnly today) =>
        Close(ContractStatus.Completed, [ContractStatus.Active], on, comment, actor, now, today);

    /// <summary>CTR-7: the client bought the asset out.</summary>
    public StatusMoved BuyOut(DateOnly on, string? comment, Actor actor, DateTimeOffset now, DateOnly today) =>
        Close(ContractStatus.BoughtOut, [ContractStatus.Active], on, comment, actor, now, today);

    /// <summary>CTR-7: the contract is terminated before its end, with a reason.</summary>
    public StatusMoved Terminate(DateOnly on, string? reason, Actor actor, DateTimeOffset now, DateOnly today)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new DomainException("Укажите причину расторжения.");
        }

        return Close(ContractStatus.Terminated, [ContractStatus.Signed, ContractStatus.Active], on, reason, actor, now, today);
    }

    /// <summary>CTR-6: opens the contract's only draft from <paramref name="base"/>; its number follows the latest revision.</summary>
    public DraftOpened OpenDraft(long draftId, IRevisionDates @base, RevisionKind kind, Actor actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(@base);
        if (kind is RevisionKind.Initial or RevisionKind.RateChange || !Enum.IsDefined(kind))
        {
            throw new DomainException("Выберите вид допсоглашения.");
        }

        if (IsClosed)
        {
            throw new ConflictException($"Договор {Number} {Describe(Status)}: допсоглашения к нему не оформляются.");
        }

        if (Draft is not null)
        {
            throw new ConflictException($"У договора {Number} уже есть черновик допсоглашения: у договора он может быть только один.");
        }

        return new DraftOpened(draftId, @base.Id, Revisions.Max(r => r.Number) + 1, kind, actor, now);
    }

    public DraftDiscarded DiscardDraft(Actor actor, DateTimeOffset now) =>
        new(RequireDraft().DraftId, actor, now);

    /// <summary>
    /// CTR-3, CTR-4: the draft's latest version becomes a revision. A termination also terminates the contract on its
    /// effective date (CTR-7) with the ground as the reason.
    /// </summary>
    public IReadOnlyList<object> SignDraft(long revisionId, DraftPayload payload, Actor actor, DateTimeOffset now, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(payload);
        var draft = RequireDraft();
        var revision = new RevisionRecorded(
            revisionId, draft.Number, draft.Kind, payload.SignedOn, payload.EffectiveFrom, payload.Snapshot, payload.Schedule, payload.Basis, draft.DraftId, actor, now);
        return draft.Kind == RevisionKind.Termination
            ? [revision, Terminate(payload.EffectiveFrom, $"Допсоглашение (редакция {draft.Number}): {payload.Basis}", actor, now, today)]
            : [revision];
    }

    /// <summary>
    /// SCH-6: the system's revision after a new index value, signed «today» and effective from the value's date. An open
    /// draft moves after it.
    /// </summary>
    public IReadOnlyList<object> ChangeRate(
        long revisionId, DateOnly signedOn, DateOnly effectiveFrom, RevisionSnapshot snapshot, PaymentSchedule schedule, string basis, DateTimeOffset now)
    {
        var number = Revisions.Max(r => r.Number) + 1;
        var revision = new RevisionRecorded(revisionId, number, RevisionKind.RateChange, signedOn, effectiveFrom, snapshot, schedule, basis, null, Actor.System, now);
        return Draft is { } draft ? [revision, new DraftRenumbered(draft.DraftId, number + 1)] : [revision];
    }

    /// <summary>PER-6: the client's compliance status changed; an older decision never overwrites a newer one.</summary>
    public ComplianceFollowed? FollowCompliance(ClientComplianceStatus status, DateTimeOffset decidedAt) =>
        decidedAt < ComplianceChangedAt || (status == Compliance && decidedAt == ComplianceChangedAt) ? null : new ComplianceFollowed(status, decidedAt);

    public OpenDraft RequireDraft() => Draft ?? throw new NotFoundException("У договора нет черновика допсоглашения.");

    public static string Describe(ContractStatus status) => status switch
    {
        ContractStatus.Signed => "подписан",
        ContractStatus.Active => "действует",
        ContractStatus.Completed => "завершён",
        ContractStatus.Terminated => "расторгнут",
        _ => "выкуплен",
    };

    private StatusMoved Close(ContractStatus to, ContractStatus[] from, DateOnly on, string? comment, Actor actor, DateTimeOffset now, DateOnly today)
    {
        EnsureDate(on, today);
        if (ActivatedOn is { } activated && on < activated)
        {
            throw new DomainException($"Дата не может быть раньше передачи предмета ({activated:dd.MM.yyyy}).");
        }

        return Move(to, from, on, comment, actor, now);
    }

    private void EnsureDate(DateOnly on, DateOnly today)
    {
        if (on < SignedOn)
        {
            throw new DomainException($"Дата не может быть раньше подписания договора ({SignedOn:dd.MM.yyyy}).");
        }

        if (on > today)
        {
            throw new DomainException("Дата не может быть в будущем.");
        }
    }

    private StatusMoved Move(ContractStatus to, ContractStatus[] from, DateOnly on, string? comment, Actor actor, DateTimeOffset now)
    {
        if (!from.Contains(Status))
        {
            throw new ConflictException($"Договор в статусе «{Describe(Status)}» нельзя перевести в статус «{Describe(to)}».");
        }

        return new StatusMoved(to, on, string.IsNullOrWhiteSpace(comment) ? null : comment.Trim(), actor, now);
    }

    // ---- The fold.

    /// <summary>The state after <paramref name="events"/>, for a command's answer: a copy, the loaded instance stays as it was.</summary>
    public Contract After(params IEnumerable<object> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        var next = JsonSerializer.Deserialize<Contract>(JsonSerializer.SerializeToUtf8Bytes(this))!;
        foreach (var e in events)
        {
            next.Fold(e);
        }

        return next;
    }

    public static Contract Create(Concluded e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var contract = new Contract
        {
            StreamKey = ModuleEventStore.StreamKey(e.ContractId),
            Id = e.ContractId,
            Number = e.Number,
            ApplicationId = e.ApplicationId,
            ApplicationNumber = e.ApplicationNumber,
            ProductId = e.ProductId,
            ProductVersionId = e.ProductVersionId,
            ProductName = e.ProductName,
            ProductVersionNumber = e.ProductVersionNumber,
            ClientId = e.ClientId,
            ClientName = e.ClientName,
            Currency = e.Currency,
            Cost = e.Cost,
            Financed = e.Financed,
            TermMonths = e.TermMonths,
            SignedOn = e.SignedOn,
            Status = ContractStatus.Signed,
            Compliance = e.Compliance,
            ComplianceChangedAt = e.At,
            DocumentVersion = 1,
            History = [new ContractStatusChange(ContractStatus.Signed, e.SignedOn, e.At, e.By.Subject, e.By.Name, $"Заявление {e.ApplicationNumber}")],
            ConcludedAt = e.At,
            ConcludedBy = e.By.Subject,
            ConcludedByName = e.By.Name,
            PartnerIds = [.. e.PartnerIds],
            OwnerUnitId = e.OwnerUnitId,
            OwnerUnitPath = e.OwnerUnitPath,
        };
        contract.Audience = DocumentVisibility.Keys(contract.OwnerUnitPath, contract.PartnerIds);
        return contract;
    }

    /// <summary>
    /// CTR-3: the register fields follow a supplementary agreement's snapshot (the client's name, the term) and a new
    /// agent joins the partners who see the contract (ORG-8).
    /// </summary>
    public void Apply(RevisionRecorded e)
    {
        ArgumentNullException.ThrowIfNull(e);
        BynSettlement = e.Snapshot.Terms.BynSettlement;
        Revisions = [.. Revisions, new RevisionHeader(e.RevisionId, e.Number, e.Kind, e.SignedOn, e.At, e.EffectiveFrom, e.By.Name, e.Basis)];
        if (Draft is { } draft && e.DraftId == draft.DraftId)
        {
            Draft = null;
        }

        if (e.Number == Revisions.Max(r => r.Number))
        {
            Characteristics = e.Snapshot.Items
                .SelectMany(i => i.Values.Where(v => v.Value is not null).Select(v => CharacteristicKey(v.Key, v.Value!)))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
        }

        if (e.Kind == RevisionKind.Initial)
        {
            return;
        }

        ClientName = e.Snapshot.Client.Party.DisplayName;
        TermMonths = e.Snapshot.Terms.TermMonths;
        PartnerIds = PartnerIds
            .Concat(e.Snapshot.Participants.Where(p => p.Role == "Agent").Select(p => p.Card.Party.Id))
            .Distinct()
            .Order()
            .ToArray();
        Audience = DocumentVisibility.Keys(OwnerUnitPath, PartnerIds);
        DocumentVersion++;
    }

    public void Apply(StatusMoved e)
    {
        ArgumentNullException.ThrowIfNull(e);
        Status = e.Status;
        if (e.Status == ContractStatus.Active)
        {
            ActivatedOn = e.On;
        }
        else
        {
            ClosedOn = e.On;
        }

        History = [.. History, new ContractStatusChange(e.Status, e.On, e.At, e.By.Subject, e.By.Name, e.Comment)];
        DocumentVersion++;
    }

    public void Apply(ComplianceFollowed e)
    {
        ArgumentNullException.ThrowIfNull(e);
        Compliance = e.Status;
        ComplianceChangedAt = e.DecidedAt;
    }

    public void Apply(DraftOpened e)
    {
        ArgumentNullException.ThrowIfNull(e);
        Draft = new OpenDraft(e.DraftId, e.BaseRevisionId, e.Number, e.Kind, 0, e.At, e.By.Subject, e.By.Name, []);
    }

    public void Apply(DraftSaved e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (Draft is { } draft && draft.DraftId == e.DraftId)
        {
            Draft = draft with { LastVersion = e.Version, Versions = [.. draft.Versions, new DraftVersionHeader(e.Version, e.At, e.By.Name, e.RestoredFrom)] };
        }
    }

    public void Apply(DraftRenumbered e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (Draft is { } draft && draft.DraftId == e.DraftId)
        {
            Draft = draft with { Number = e.Number };
        }
    }

    public void Apply(DraftDiscarded e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (Draft?.DraftId == e.DraftId)
        {
            Draft = null;
        }
    }

    public void Apply(DocumentPrinted e)
    {
        // DOC-3: the printed document is a document of its own; the contract's state does not change.
        ArgumentNullException.ThrowIfNull(e);
    }

    public void Apply(PrintedDocumentsExpired e) => ArgumentNullException.ThrowIfNull(e);

    public void Apply(OwnerMoved e)
    {
        ArgumentNullException.ThrowIfNull(e);
        OwnerUnitPath = e.OwnerUnitPath;
        Audience = DocumentVisibility.Keys(OwnerUnitPath, PartnerIds);
    }

    private void Fold(object e)
    {
        switch (e)
        {
            case RevisionRecorded x: Apply(x); break;
            case StatusMoved x: Apply(x); break;
            case ComplianceFollowed x: Apply(x); break;
            case DraftOpened x: Apply(x); break;
            case DraftSaved x: Apply(x); break;
            case DraftRenumbered x: Apply(x); break;
            case DraftDiscarded x: Apply(x); break;
            case DocumentPrinted x: Apply(x); break;
            case PrintedDocumentsExpired x: Apply(x); break;
            case OwnerMoved x: Apply(x); break;
            default: throw new ArgumentException($"{e.GetType().Name} is not an event of a contract.", nameof(e));
        }
    }
}
