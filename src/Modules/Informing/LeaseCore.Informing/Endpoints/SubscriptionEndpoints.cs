using System.Security.Claims;
using LeaseCore.Billing.Contracts;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Formulas;
using LeaseCore.Informing.Contracts;
using LeaseCore.Informing.Domain;
using LeaseCore.Informing.Letters;
using LeaseCore.Informing.Mail;
using LeaseCore.Informing.Persistence;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using LeaseCore.SharedKernel.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using MimeKit;
using Wolverine;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Informing.Endpoints;

/// <summary>
/// The subscriptions: which event of a contract writes to the client, when, on which condition, for which products, with
/// which template and files. Staff read; <see cref="Policies.InformingWrite"/> keeps them.
/// </summary>
[Tags("Informing")]
[RequiresFeature(Features.Informing)]
public static class SubscriptionEndpoints
{
    public const int MaxOffsetDays = 90;
    public const int MaxRepeatEveryDays = 60;
    public const int MaxRepeatTimes = 10;
    public const int MaxConditions = 20;
    public const int MaxAttachments = 5;

    [NonTransactional]
    [WolverineGet("/api/informing/catalog")]
    [Authorize(Policy = Policies.Staff)]
    public static CatalogDto Catalog() =>
        new CatalogDto(
            [.. EventCatalog.Events.Select(e => new EventDto(
                e.Event, e.Name, e.Description, e.Timing, e.DateLabel,
                [.. e.Fields.Select(f => new FieldDto(f.Name, f.Type, f.Label, f.Group, f.Options))],
                e.DefaultConditions))],
            FormulaEngine.Functions);

    [NonTransactional]
    [WolverineGet("/api/informing/summary")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<SummaryDto> Summary(
        InformingDbContext db, IMessageBus bus, TimeProvider clock, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var settings = await LetterReader.SettingsAsync(db, clock, ct);
        var zone = SendCalendar.Zone(settings.TimeZone);
        var today = LetterReader.Today(now, zone);
        var dayStart = new DateTimeOffset(today.ToDateTime(TimeOnly.MinValue), zone.GetUtcOffset(today.ToDateTime(TimeOnly.MinValue))).ToUniversalTime();
        var subscriptions = await db.Subscriptions.AsNoTracking().Select(s => s.Enabled).ToListAsync(ct);
        var queued = await db.Letters.CountAsync(l => l.Status == LetterStatus.Queued, ct);
        var waiting = await db.Letters.CountAsync(l => l.Status == LetterStatus.Queued && l.Mode == DeliveryMode.Batch && l.SendAt > now, ct);
        var sent = await db.Letters.CountAsync(l => l.Status == LetterStatus.Sent && l.SentAt >= dayStart, ct);
        var failed = await db.Letters.CountAsync(l => l.Status == LetterStatus.Failed, ct);
        var next = await LetterReader.SendAtAsync(bus, settings, DeliveryMode.Batch, now, ct);
        return new SummaryDto(subscriptions.Count, subscriptions.Count(e => e), queued, waiting, sent, failed, next);
    }

    [NonTransactional]
    [WolverineGet("/api/informing/subscriptions")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<List<SubscriptionRow>> List(InformingDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var since = clock.GetUtcNow().AddDays(-30);
        var subscriptions = await db.Subscriptions.AsNoTracking().OrderBy(s => s.Event).ThenBy(s => s.Name).ToListAsync(ct);
        var templates = await db.Templates.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Name, ct);
        var sent = await db.Letters.Where(l => l.Status == LetterStatus.Sent)
            .GroupBy(l => l.SubscriptionId)
            .Select(g => new { g.Key, Count = g.Count(), Recent = g.Count(l => l.SentAt >= since), Last = g.Max(l => l.SentAt) })
            .ToDictionaryAsync(x => x.Key, ct);
        return subscriptions.Select(s =>
        {
            var definition = EventCatalog.For(s.Event);
            var stats = sent.GetValueOrDefault(s.Id);
            return new SubscriptionRow(
                s.Id, s.Name, s.Event, definition.Name, s.Enabled, s.OffsetDays, s.WorkingDaysOnly, s.Mode, s.ProductIds, s.ExcludedProductIds,
                ConditionFormula.Describe(s.Conditions, s.Formula, definition), s.TemplateId, templates.GetValueOrDefault(s.TemplateId),
                s.Attachments.Count, s.RepeatEveryDays, s.RepeatTimes, stats?.Count ?? 0, stats?.Last, s.UpdatedAt, s.UpdatedByName, stats?.Recent ?? 0);
        }).ToList();
    }

    [NonTransactional]
    [WolverineGet("/api/informing/subscriptions/{id:long}")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<SubscriptionDto> Get(long id, InformingDbContext db, CancellationToken ct) =>
        ToDto(await FindAsync(db, id, ct));

    [WolverinePost("/api/informing/subscriptions")]
    [Authorize(Policy = Policies.InformingWrite)]
    public static async Task<Created<SubscriptionDto>> Create(
        SubscriptionRequest request, InformingDbContext db, TimeProvider clock, ClaimsPrincipal user, CancellationToken ct)
    {
        await CheckAsync(db, request, ct);
        var subscription = Subscription.Create(request.Draft(), Author(user), clock.GetUtcNow());
        db.Subscriptions.Add(subscription);
        await db.SaveChangesAsync(ct);
        return TypedResults.Created($"/api/informing/subscriptions/{subscription.Id}", ToDto(subscription));
    }

    [WolverinePut("/api/informing/subscriptions/{id:long}")]
    [Authorize(Policy = Policies.InformingWrite)]
    public static async Task<SubscriptionDto> Update(
        long id, SubscriptionRequest request, InformingDbContext db, TimeProvider clock, ClaimsPrincipal user, CancellationToken ct)
    {
        var subscription = await FindAsync(db, id, ct);
        subscription.EnsureVersion(request.Version);
        await CheckAsync(db, request, ct);
        subscription.Update(request.Draft(), Author(user), clock.GetUtcNow());
        await SaveAsync(db, subscription, ct);
        return ToDto(subscription);
    }

    [WolverinePost("/api/informing/subscriptions/{id:long}/enabled")]
    [Authorize(Policy = Policies.InformingWrite)]
    public static async Task<SubscriptionDto> SetEnabled(
        long id, SubscriptionEnabledRequest request, InformingDbContext db, TimeProvider clock, ClaimsPrincipal user, CancellationToken ct)
    {
        var subscription = await FindAsync(db, id, ct);
        subscription.SetEnabled(request.Enabled, Author(user), clock.GetUtcNow());
        await SaveAsync(db, subscription, ct);
        return ToDto(subscription);
    }

    [WolverineDelete("/api/informing/subscriptions/{id:long}")]
    [Authorize(Policy = Policies.InformingWrite)]
    public static async Task<NoContent> Delete(
        long id, InformingDbContext db, CancellationToken ct)
    {
        var subscription = await FindAsync(db, id, ct);
        db.Subscriptions.Remove(subscription);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    [WolverinePost("/api/informing/subscriptions/preview")]
    [Authorize(Policy = Policies.InformingWrite)]
    public static async Task<PreviewDto> Preview(
        PreviewRequest request, InformingDbContext db, IMessageBus bus, UnitScope scope, TimeProvider clock, CancellationToken ct) =>
        (await PreviewAsync(db, bus, scope, clock, request.Subscription, request.Contract, ct)).Preview;

    [WolverinePost("/api/informing/subscriptions/test")]
    [Authorize(Policy = Policies.InformingWrite)]
    public static async Task<NoContent> SendTest(
        TestLetterRequest request, InformingDbContext db, IMessageBus bus, UnitScope scope, TimeProvider clock,
        LetterAttachments attachments, IMailSender mail, CancellationToken ct)
    {
        if (!MailboxAddress.TryParse(request.Email?.Trim(), out _))
        {
            throw new DomainValidationException("Проверьте адрес.", new Dictionary<string, string[]> { ["email"] = ["Укажите адрес электронной почты."] });
        }

        var (preview, contract) = await PreviewAsync(db, bus, scope, clock, request.Subscription, request.Contract, ct);
        if (preview.Subject is null || preview.Body is null || contract is null)
        {
            throw new DomainException(preview.Problem ?? preview.Error ?? "Письмо по этому договору не собрать.");
        }

        var settings = await LetterReader.SettingsAsync(db, clock, ct);
        var today = LetterReader.Today(clock.GetUtcNow(), SendCalendar.Zone(settings.TimeZone));
        var files = await attachments.BuildAsync(request.Subscription.Attachments ?? [], contract, today, ct);
        try
        {
            await mail.SendAsync(LetterDispatcher.Message(settings, request.Email!.Trim(), $"[Тест] {preview.Subject}", preview.Body, files), ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            throw new DomainException($"Почтовый сервер не принял письмо: {e.Message}");
        }

        return TypedResults.NoContent();
    }

    [NonTransactional]
    [WolverineGet("/api/informing/products/{productId:long}/subscriptions")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<List<ProductSubscriptionDto>> ListForProduct(
        long productId, InformingDbContext db, CancellationToken ct)
    {
        var templates = await db.Templates.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Name, ct);
        var subscriptions = await db.Subscriptions.AsNoTracking().OrderBy(s => s.Event).ThenBy(s => s.Name).ToListAsync(ct);
        return subscriptions
            .Where(s => s.ProductIds.Length == 0 || s.ProductIds.Contains(productId))
            .Select(s => new ProductSubscriptionDto(
                s.Id, s.Name, s.Event, EventCatalog.Describe(s.Event), s.OffsetDays, s.Mode, s.Enabled, s.ProductIds.Length == 0,
                s.CoversProduct(productId), templates.GetValueOrDefault(s.TemplateId)))
            .ToList();
    }

    [WolverinePut("/api/informing/products/{productId:long}/subscriptions/{id:long}")]
    [Authorize(Policy = Policies.InformingWrite)]
    public static async Task<NoContent> UpdateForProduct(
        long productId, long id, ProductSubscriptionRequest request, InformingDbContext db, TimeProvider clock, ClaimsPrincipal user,
        CancellationToken ct)
    {
        var subscription = await FindAsync(db, id, ct);
        subscription.SetForProduct(productId, request.Enabled, Author(user), clock.GetUtcNow());
        await SaveAsync(db, subscription, ct);
        return TypedResults.NoContent();
    }

    // «Привязать существующую»: a subscription of other products starts writing about this one too.
    [WolverinePost("/api/informing/products/{productId:long}/subscriptions/{id:long}/bind")]
    [Authorize(Policy = Policies.InformingWrite)]
    public static async Task<NoContent> BindToProduct(
        long productId, long id, InformingDbContext db, TimeProvider clock, ClaimsPrincipal user, CancellationToken ct)
    {
        var subscription = await FindAsync(db, id, ct);
        subscription.BindProduct(productId, Author(user), clock.GetUtcNow());
        await SaveAsync(db, subscription, ct);
        return TypedResults.NoContent();
    }

    internal static string? Author(ClaimsPrincipal user) => user.FindFirst("name")?.Value ?? user.Identity?.Name;

    private static async Task SaveAsync(InformingDbContext db, Subscription subscription, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException($"Подписку «{subscription.Name}» уже изменили. Обновите страницу.");
        }
    }

    private static async Task<Subscription> FindAsync(InformingDbContext db, long id, CancellationToken ct) =>
        await db.Subscriptions.SingleOrDefaultAsync(s => s.Id == id, ct) ?? throw new NotFoundException("Подписка не найдена.");

    private static SubscriptionDto ToDto(Subscription s) => new(
        s.Id, s.Name, s.Event, s.Enabled, s.OffsetDays, s.WorkingDaysOnly, s.Mode, s.ProductIds, s.ExcludedProductIds, s.Conditions, s.Formula,
        ConditionFormula.Describe(s.Conditions, s.Formula, EventCatalog.For(s.Event)), s.TemplateId, s.Attachments, s.RepeatEveryDays, s.RepeatTimes,
        s.CreatedAt, s.UpdatedAt, s.UpdatedByName, s.Version);

    /// <summary>Every rule of the form at once, keyed by the field, so the form shows each error next to it.</summary>
    internal static async Task CheckAsync(InformingDbContext db, SubscriptionRequest request, CancellationToken ct, bool preview = false)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        void Add(string key, string message) => errors[key] = [.. errors.GetValueOrDefault(key) ?? [], message];

        if (string.IsNullOrWhiteSpace(request.Name) && !preview)
        {
            Add("name", "Назовите подписку.");
        }
        else if (request.Name?.Trim().Length > Subscription.NameMaxLength)
        {
            Add("name", $"Не длиннее {Subscription.NameMaxLength} символов.");
        }

        var definition = EventCatalog.Events.FirstOrDefault(e => e.Event == request.Event);
        if (definition is null)
        {
            Add("event", "Выберите событие.");
            throw new DomainValidationException("Проверьте подписку.", errors);
        }

        if (!Enum.IsDefined(request.Mode))
        {
            Add("mode", "Выберите режим отправки.");
        }

        if (definition.Timing == EventTiming.Instant)
        {
            if (request.OffsetDays != 0)
            {
                Add("offsetDays", "Письмо о событии уходит, когда оно наступило: сдвиг в днях только у событий с датой.");
            }

            if (request.RepeatEveryDays is not null)
            {
                Add("repeatEveryDays", "Повторы есть только у событий с датой.");
            }
        }
        else if (Math.Abs(request.OffsetDays) > MaxOffsetDays)
        {
            Add("offsetDays", $"Не больше {MaxOffsetDays} дней до или после даты.");
        }

        if (request.RepeatEveryDays is { } every)
        {
            if (every < 1 || every > MaxRepeatEveryDays)
            {
                Add("repeatEveryDays", $"От 1 до {MaxRepeatEveryDays} дней.");
            }

            if (request.RepeatTimes is not { } times || times < 1 || times > MaxRepeatTimes)
            {
                Add("repeatTimes", $"От 1 до {MaxRepeatTimes} повторов.");
            }
        }

        var conditions = request.Conditions ?? [];
        if (conditions.Count > MaxConditions)
        {
            Add("conditions", $"Не больше {MaxConditions} условий.");
        }
        else
        {
            foreach (var (key, messages) in ConditionFormula.Check(conditions, request.Formula, definition))
            {
                errors[key] = [.. messages];
            }
        }

        var template = await db.Templates.AsNoTracking().SingleOrDefaultAsync(t => t.Id == request.TemplateId, ct);
        if (template is null)
        {
            Add("templateId", "Выберите шаблон письма.");
        }
        else
        {
            var known = definition.Fields.Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
            if (TemplateText.Unknown(template.Subject, template.Body, known) is { Count: > 0 } unknown)
            {
                Add("templateId", $"В шаблоне есть теги, которых нет у события «{definition.Name}»: {string.Join(", ", unknown.Select(t => $"{{{{{t}}}}}"))}.");
            }
        }

        var attachments = request.Attachments ?? [];
        if (attachments.Count > MaxAttachments)
        {
            Add("attachments", $"Не больше {MaxAttachments} вложений.");
        }

        for (var i = 0; i < attachments.Count; i++)
        {
            var spec = attachments[i];
            if (!Enum.IsDefined(spec.Kind) || !Enum.IsDefined(spec.Format))
            {
                Add($"attachments[{i}]", "Выберите вложение и формат.");
            }
            else if (spec.Kind == AttachmentKind.File)
            {
                if (spec.FileId is not { } fileId || !await db.Files.AnyAsync(f => f.Id == fileId, ct))
                {
                    Add($"attachments[{i}]", "Выберите загруженный файл.");
                }
            }
            else if (spec.FileId is not null)
            {
                Add($"attachments[{i}]", "Файл прикладывается только к вложению «Файл».");
            }
        }

        if (attachments.Where(a => a.Kind != AttachmentKind.File).GroupBy(a => a.Kind).Any(g => g.Count() > 1))
        {
            Add("attachments", "Каждый документ договора прикладывается один раз.");
        }

        if (errors.Count > 0)
        {
            throw new DomainValidationException("Проверьте подписку.", errors);
        }
    }

    /// <summary>
    /// «Проверка на договоре»: what the subscription would write about a contract now. A dated event takes the next
    /// charge of the schedule (the last one for the end of the contract). The contract must be visible to the user.
    /// </summary>
    private static async Task<(PreviewDto Preview, InformingContract? Contract)> PreviewAsync(
        InformingDbContext db, IMessageBus bus, UnitScope scope, TimeProvider clock, SubscriptionRequest request, string number, CancellationToken ct)
    {
        await CheckAsync(db, request, ct, preview: true);
        var definition = EventCatalog.For(request.Event);
        var facts = await FactsAsync(db, bus, scope, clock, request.Event, number, ct);
        var contract = facts.Contract;
        if (facts.Values is not { } values || facts.Tags is not { } tags)
        {
            return (Empty(contract, definition, request, facts.Problem), contract);
        }

        var formula = ConditionFormula.Of(request.Conditions ?? [], request.Formula, definition);
        var (holds, error) = LetterFacts.Holds(formula, values);
        var template = await db.Templates.AsNoTracking().SingleAsync(t => t.Id == request.TemplateId, ct);
        var draft = request.Draft();
        var covers = draft.ProductIds.Count == 0 || draft.ProductIds.Contains(contract.ProductId);
        return (new PreviewDto(
            contract.Id,
            contract.Number,
            contract.ClientName,
            covers,
            facts.Occurrence,
            ConditionFormula.Describe(request.Conditions ?? [], request.Formula, definition),
            formula,
            error is null ? holds : null,
            error,
            facts.Recipient,
            TemplateText.Render(template.Subject, tags),
            TemplateText.Render(template.Body, tags),
            [.. (request.Attachments ?? []).Select(a => LetterAttachments.Describe(a.Kind))],
            [.. definition.Fields.Select(f => new PreviewValue(f.Name, f.Label, tags[f.Name]))],
            facts.Recipient is null ? "У клиента нет адреса электронной почты: письмо не уйдёт." : null), contract);
    }

    /// <summary>
    /// What an event would carry about a contract now, for «Проверка на договоре» and the template preview (design I4). A
    /// dated event takes the next charge of the schedule (the last one for the end of the contract). The contract must be
    /// visible to the user.
    /// </summary>
    internal static async Task<ContractFacts> FactsAsync(
        InformingDbContext db, IMessageBus bus, UnitScope scope, TimeProvider clock, InformingEvent @event, string number, CancellationToken ct)
    {
        var contract = (await bus.InvokeAsync<InformingContracts>(new GetInformingContracts([], [number?.Trim() ?? string.Empty]), ct)).Contracts.SingleOrDefault();
        if (contract is null || !scope.Sees(Permissions.ContractRead, contract.OwnerUnitPath))
        {
            throw new NotFoundException($"Договор «{number}» не найден.");
        }

        var definition = EventCatalog.For(@event);
        var settings = await LetterReader.SettingsAsync(db, clock, ct);
        var today = LetterReader.Today(clock.GetUtcNow(), SendCalendar.Zone(settings.TimeZone));
        var data = new Dictionary<string, string>(StringComparer.Ordinal);
        string? occurrence = null;
        if (definition.Timing == EventTiming.Dated)
        {
            var charges = (await bus.InvokeAsync<ScheduledCharges>(
                new GetScheduledCharges(DateOnly.MinValue, DateOnly.MaxValue, contract.Id), ct)).Charges;
            var charge = @event == InformingEvent.ContractEnds
                ? charges.FirstOrDefault(c => c.IsLast)
                : charges.FirstOrDefault(c => c.Due >= today) ?? charges.LastOrDefault();
            if (charge is null)
            {
                return new ContractFacts(contract, null, null, null, null, "У договора нет графика платежей: проверить событие с датой не на чем.");
            }

            data[OccurrenceData.ChargeId] = charge.ChargeId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            occurrence = $"Платёж № {charge.Number} от {charge.Due:dd.MM.yyyy}";
        }
        else
        {
            data[OccurrenceData.On] = OccurrenceData.Date(today);
            if (@event == InformingEvent.PaymentReceived)
            {
                data[OccurrenceData.Amount] = OccurrenceData.Number(1000m);
                data[OccurrenceData.Currency] = contract.Currency;
                occurrence = $"Пример поступления 1 000,00 {contract.Currency} сегодня";
            }
        }

        var read = await LetterReader.ReadAsync(bus, contract.Id, data, today, ct);
        if (read.Source is null)
        {
            return new ContractFacts(contract, null, null, occurrence, null, read.Problem);
        }

        var values = LetterFacts.Values(definition, read.Source);
        var recipient = read.Emails.FirstOrDefault(e => MailboxAddress.TryParse(e, out _));
        return new ContractFacts(contract, values, LetterFacts.Tags(definition, values), occurrence, recipient, null);
    }

    private static PreviewDto Empty(InformingContract contract, EventDefinition definition, SubscriptionRequest request, string? problem) => new(
        contract.Id, contract.Number, contract.ClientName, true, null, ConditionFormula.Describe(request.Conditions ?? [], request.Formula, definition),
        null, null, null, null, null, null, [], [], problem);
}

/// <param name="Values">The facts for a condition; none with <paramref name="Problem"/>.</param>
/// <param name="Tags">The same as text for a template.</param>
internal sealed record ContractFacts(
    InformingContract Contract,
    IReadOnlyDictionary<string, object?>? Values,
    IReadOnlyDictionary<string, string>? Tags,
    string? Occurrence,
    string? Recipient,
    string? Problem);
