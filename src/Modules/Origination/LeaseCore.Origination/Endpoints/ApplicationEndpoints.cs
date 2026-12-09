using System.Globalization;
using System.Security.Claims;
using System.Text.Json.Nodes;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Documents;
using LeaseCore.Infrastructure.Authorization;
using LeaseCore.Infrastructure.EventSourcing;
using LeaseCore.Infrastructure.Files;
using LeaseCore.Infrastructure.Locks;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Infrastructure.Security;
using LeaseCore.Infrastructure.Web;
using LeaseCore.Origination.Checking;
using LeaseCore.Origination.Contracts;
using LeaseCore.Origination.Domain;
using LeaseCore.Origination.Domain.Events;
using LeaseCore.Origination.Credit;
using LeaseCore.Origination.Files;
using LeaseCore.Parties.Contracts;
using LeaseCore.Products.Contracts;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using Marten;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wolverine;
using Wolverine.Http;
using Wolverine.Marten;

namespace LeaseCore.Origination.Endpoints;

/// <summary>
/// APP-1–5 and CMN-2 over the application's event stream (docs/marten.md). A read opens a query session, outside any
/// transaction; a change fetches the stream for writing, appends the event its decider returns and answers with the
/// integration event as a cascaded message: Wolverine commits the events, the snapshot and the outgoing message in one
/// transaction. Visibility (ORG-4) is the document's audience: an invisible application is a 404, and so are its files.
/// Every change carries the version the client read (APP-3) in <c>If-Match</c>.
/// </summary>
[Tags("Origination")]
[MartenStore(typeof(IOriginationStore))]
public static class ApplicationEndpoints
{
    /// <summary>SRC-1: sorting by a register column; ties and the default (newest first) go by id.</summary>
    private static IQueryable<Application> Sort(IQueryable<Application> query, string? sort, bool descending)
    {
        IOrderedQueryable<Application> ordered = sort?.ToUpperInvariant() switch
        {
            "NUMBER" => descending ? query.OrderByDescending(a => a.Number) : query.OrderBy(a => a.Number),
            "DATE" => descending ? query.OrderByDescending(a => a.Date) : query.OrderBy(a => a.Date),
            "CLIENT" => descending ? query.OrderByDescending(a => a.ClientName) : query.OrderBy(a => a.ClientName),
            "PRODUCT" => descending ? query.OrderByDescending(a => a.ProductName) : query.OrderBy(a => a.ProductName),
            "STATUS" => descending ? query.OrderByDescending(a => a.Status) : query.OrderBy(a => a.Status),
            "COST" => descending ? query.OrderByDescending(a => a.TotalCost) : query.OrderBy(a => a.TotalCost),
            "UPDATED" => descending ? query.OrderByDescending(a => a.UpdatedAt) : query.OrderBy(a => a.UpdatedAt),
            null or "" => descending ? query.OrderByDescending(a => a.Id) : query.OrderBy(a => a.Id),
            _ => throw new DomainException($"Сортировка «{sort}» не поддерживается."),
        };
        return descending ? ordered.ThenByDescending(a => a.Id) : ordered.ThenBy(a => a.Id);
    }

    private static ApplicationListItem ToListItem(Application a) => new(
        a.Id, a.Number, a.Date, a.Status, a.ProductId, a.ProductName, a.ProductVersionNumber, a.ClientId, a.ClientName,
        a.TotalCost, a.Currency, a.OwnerUnitId, a.UpdatedAt);

    private static readonly XlsxExport<ApplicationListItem> Export = new XlsxExport<ApplicationListItem>()
        .Column("Номер", a => a.Number, width: 18)
        .Column("Дата", a => a.Date, XlsxFormat.Date, 12)
        .Column("Статус", a => a.Status, s => Capitalize(Application.Describe(s)), width: 18)
        .Column("Продукт", a => a.ProductName, width: 28)
        .Column("Версия продукта", a => a.ProductVersionNumber, XlsxFormat.Integer, 10)
        .Column("Клиент", a => a.ClientName, width: 36)
        .Column("Стоимость", a => a.TotalCost, XlsxFormat.Money, 16)
        .Column("Валюта", a => a.Currency, width: 8)
        .Column("Изменено", a => a.UpdatedAt, XlsxFormat.DateTime, 17);

    /// <summary>The register's stage cards: an application without a contract yet, or one that left the way.</summary>
    private static readonly ApplicationStatus[] OpenStatuses = [ApplicationStatus.Draft, ApplicationStatus.UnderReview, ApplicationStatus.Approved];

    private static readonly ApplicationStatus[] ClosedStatuses = [ApplicationStatus.Rejected, ApplicationStatus.Withdrawn, ApplicationStatus.Expired];

    /// <summary>SRC-1: the register's filters, shared by the page and the export; only what the caller sees (ORG-4).</summary>
    private static IQueryable<Application> Filter(
        IQuerySession session, UnitScope scope, string? number, string? client, long? productId, ApplicationStatus? status, long? clientId = null,
        string? stage = null)
    {
        var query = session.Query<Application>().VisibleTo(scope);
        query = stage?.ToUpperInvariant() switch
        {
            null or "" => query,
            "OPEN" => query.Where(a => OpenStatuses.Contains(a.Status)),
            "CLOSED" => query.Where(a => ClosedStatuses.Contains(a.Status)),
            _ => throw new DomainException($"Этап «{stage}» не поддерживается."),
        };

        // PER-1: the applications of one party, for its card.
        if (clientId is not null)
        {
            query = query.Where(a => a.ClientId == clientId);
        }

        if (!string.IsNullOrWhiteSpace(number))
        {
            var text = number.Trim();
            query = query.Where(a => a.Number.Contains(text, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(client))
        {
            var text = client.Trim();
            query = query.Where(a => a.ClientName != null && a.ClientName.Contains(text, StringComparison.OrdinalIgnoreCase));
        }

        if (productId is not null)
        {
            query = query.Where(a => a.ProductId == productId);
        }

        if (status is not null)
        {
            query = query.Where(a => a.Status == status);
        }

        return query;
    }

    [WolverineGet("/api/applications")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<PagedResult<ApplicationListItem>> List(
        IQuerySession session, UnitScope scope, string? number, string? client, long? productId, ApplicationStatus? status, string? stage,
        long? clientId, string? sort, bool? desc, int? page, int? pageSize, CancellationToken ct)
    {
        var size = Math.Clamp(pageSize ?? 50, 1, 200);
        var current = Math.Max(page ?? 1, 1);
        var query = Filter(session, scope, number, client, productId, status, clientId, stage);
        var total = await query.CountAsync(ct);
        var items = await Sort(query, sort, desc ?? true)
            .Skip((current - 1) * size)
            .Take(size)
            .ToListAsync(ct);
        return new PagedResult<ApplicationListItem>(items.Select(ToListItem).ToList(), total, current, size);
    }

    // The register's stage cards: how many visible applications each status holds under the other filters.
    [WolverineGet("/api/applications/stages")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<List<ApplicationStageCount>> Stages(
        IQuerySession session, UnitScope scope, string? number, string? client, long? productId, CancellationToken ct)
    {
        var stages = new List<ApplicationStageCount>();
        foreach (var status in Enum.GetValues<ApplicationStatus>())
        {
            stages.Add(new ApplicationStageCount(status, await Filter(session, scope, number, client, productId, status).CountAsync(ct)));
        }

        return stages;
    }

    // SRC-4: the register with the same filters and order, as xlsx.
    [WolverineGet("/api/applications/export")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<IResult> ExportXlsx(
        IQuerySession session, UnitScope scope, string? number, string? client, long? productId, ApplicationStatus? status, string? stage,
        string? sort, bool? desc, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        var rows = await Sort(Filter(session, scope, number, client, productId, status, stage: stage), sort, desc ?? true)
            .Take(XlsxExport<ApplicationListItem>.MaxRows)
            .ToListAsync(ct);
        return Export.File(http, "Заявления", rows.Select(ToListItem).ToList(), Today(clock));
    }

    [WolverineGet("/api/applications/{id:long}")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<Results<Ok<ApplicationDto>, NotFound>> Get(
        long id, IQuerySession session, UnitScope scope, HttpResponse response, CancellationToken ct)
    {
        var application = await LoadVisibleAsync(session, scope, id, ct);
        return application is null ? TypedResults.NotFound() : TypedResults.Ok(await ToDtoAsync(application, response, ct));
    }

    // APP-1: the application takes the product version in force today and keeps it.
    [WolverinePost("/api/applications")]
    [Authorize(Policy = Policies.ApplicationOriginate)]
    public static async Task<(Created<ApplicationDto>, OutgoingMessages)> Create(
        CreateApplicationRequest request, IDocumentSession session, IMessageBus bus, UnitScope scope, ILogger<Application> logger,
        TimeProvider clock, ClaimsPrincipal user, HttpContext http, CancellationToken ct)
    {
        scope.EnsureNotSupplierPartner();
        var (unitId, unitPath) = scope.RequireUnit();
        var today = Today(clock);
        var active = await bus.InvokeAsync<ActiveProductVersion>(new GetActiveProductVersion(request.ProductId, today), ct);
        if (active.ProductVersionId is not { } versionId)
        {
            throw new DomainException("У продукта нет версии, действующей сегодня: заявление по нему оформить нельзя.");
        }

        var product = await bus.InvokeAsync<ProductVersionSummary>(new GetProductVersionSummary(versionId), ct);
        var id = await session.NextIdAsync(OriginationModule.IdSequence, ct);
        var number = $"З-{today.Year.ToString(CultureInfo.InvariantCulture)}-{await session.NextIdAsync(OriginationModule.NumberSequence, ct):D6}";
        var actor = Author(user);
        var now = clock.GetUtcNow();
        var opened = new Opened(
            id, number, today, product.ProductId, product.ProductName, versionId, product.Number, unitId, unitPath.ToString(), scope.PartnerId, actor, now);
        var application = Application.Create(opened);
        var events = new List<object> { opened };
        var messages = new OutgoingMessages
        {
            new ApplicationStarted(
                id, number, today, product.ProductId, product.ProductName, unitId, unitPath.ToString(), actor.Subject, actor.Name, scope.PartnerId, now),
        };

        if (request.Document is { } document)
        {
            if (!SensitiveDataMasking.CanReadSensitive(http, unitPath.ToString())
                && (document.Leaseback is not null || document.Collateral is { Count: > 0 }))
            {
                throw new ForbiddenException("У сотрудника нет доступа к сведениям об обеспечении.");
            }
            var saved = application.Save(await ResolveDocumentAsync(bus, application, document, product.FormOptions, ct),
                await ClientNameAsync(bus, scope, document, ct), actor, now);
            events.Add(saved);
            application = application.After(saved);
            messages.Add(DraftSaved(application, now));
        }

        scope.EnsureWritable(unitPath.ToString());
        session.Events.StartStream<Application>(application.StreamKey, events);
        OriginationLog.Created(logger, number, id, product.ProductId, product.Number);
        return (TypedResults.Created($"/api/applications/{id}", await ToDtoAsync(application, http.Response, ct)), messages);
    }

    // APP-3: the whole document in one request; APP-4: a draft is saved incomplete.
    [WolverinePut("/api/applications/{id:long}")]
    [Authorize(Policy = Policies.ApplicationOriginate)]
    public static async Task<(Results<Ok<ApplicationDto>, NotFound>, OutgoingMessages)> Update(
        long id, SaveApplicationRequest request, HttpRequest http, IDocumentSession session, IMessageBus bus, UnitScope scope, EditLocks locks,
        TimeProvider clock, CancellationToken ct)
    {
        var stream = await session.Events.FetchForWriting<Application>(ModuleEventStore.StreamKey(id), ct);
        if (stream.Aggregate is not { } application || !scope.Sees(application))
        {
            return (TypedResults.NotFound(), []);
        }

        scope.EnsureWritable(application.OwnerUnitPath);

        EnsureEditableBy(scope, application);
        var now = clock.GetUtcNow();
        await locks.EnsureNotLockedByOtherAsync(ApplicationLock(id), http.HttpContext.User.FindFirst("sub")?.Value, now, ct);
        application.EnsureVersion(ExpectedVersion(http, required: true)!.Value);
        var document = request.Document ?? ApplicationDocument.Empty;
        if (!SensitiveDataMasking.CanReadSensitive(http.HttpContext, application.OwnerUnitPath))
        {
            document = await SensitiveCharacteristics.KeepStoredAsync(bus, application.Document, document, ct);
            document = document with { Leaseback = application.Document.Leaseback, Collateral = application.Document.Collateral };
        }

        var actor = Author(http.HttpContext.User);
        var product = await bus.InvokeAsync<ProductVersionSummary>(new GetProductVersionSummary(application.ProductVersionId), ct);
        var saved = application.Save(await ResolveDocumentAsync(bus, application, document, product.FormOptions, ct),
            await ClientNameAsync(bus, scope, document, ct), actor, now);
        var events = new List<object> { saved };
        var messages = new OutgoingMessages();

        // CMN-2: the uploads the document no longer links are dropped; their objects go after the commit.
        var dropped = application.Files.Where(f => saved.Document.FileList.All(l => l.FileId != f.Id)).ToList();
        if (dropped.Count > 0)
        {
            events.Add(new FilesRemoved(dropped.Select(f => f.Id).ToList(), actor, now));
            messages.Add(new DeleteStoredFiles(dropped.Select(f => f.StorageKey).ToList()));
        }

        stream.AppendMany(events);
        application = application.After(events);
        messages.Add(DraftSaved(application, now));
        return (TypedResults.Ok(await ToDtoAsync(application, http.HttpContext.Response, ct)), messages);
    }

    // APP-7: who is editing the application; the lock lives five minutes and the form extends it while open.
    [WolverineGet("/api/applications/{id:long}/lock")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<Results<Ok<EditLockState>, NoContent, NotFound>> GetLock(
        long id, IQuerySession session, UnitScope scope, EditLocks locks, TimeProvider clock, ClaimsPrincipal user, CancellationToken ct)
    {
        if (await LoadVisibleAsync(session, scope, id, ct) is null)
        {
            return TypedResults.NotFound();
        }

        return await locks.GetAsync(ApplicationLock(id), user.FindFirst("sub")?.Value, clock.GetUtcNow(), ct) is { } state
            ? TypedResults.Ok(state)
            : TypedResults.NoContent();
    }

    [WolverinePost("/api/applications/{id:long}/lock")]
    [Authorize(Policy = Policies.ApplicationOriginate)]
    public static async Task<Results<Ok<EditLockState>, NotFound>> TakeLock(
        long id, bool? force, IQuerySession session, UnitScope scope, EditLocks locks, TimeProvider clock, ClaimsPrincipal user, CancellationToken ct)
    {
        var application = await LoadVisibleAsync(session, scope, id, ct);
        if (application is null)
        {
            return TypedResults.NotFound();
        }

        EnsureEditableBy(scope, application);
        var author = Author(user);
        return TypedResults.Ok(await locks.AcquireAsync(ApplicationLock(id), author.Subject ?? "?", author.Name ?? "?", clock.GetUtcNow(), force == true, ct));
    }

    [WolverineDelete("/api/applications/{id:long}/lock")]
    [Authorize(Policy = Policies.ApplicationOriginate)]
    public static async Task<NoContent> ReleaseLock(long id, EditLocks locks, ClaimsPrincipal user, CancellationToken ct)
    {
        await locks.ReleaseAsync(ApplicationLock(id), user.FindFirst("sub")?.Value ?? "?", ct);
        return TypedResults.NoContent();
    }

    // APP-4: what would stop the application from going to review, and the product's terms for it.
    [WolverinePost("/api/applications/{id:long}/check")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<Results<Ok<ApplicationCheckDto>, NotFound>> Check(
        long id, IQuerySession session, UnitScope scope, ApplicationReview review, CancellationToken ct)
    {
        var application = await LoadVisibleAsync(session, scope, id, ct);
        return application is null ? TypedResults.NotFound() : TypedResults.Ok(ApplicationCheckDto.From(await review.CheckAsync(application, ct)));
    }

    [WolverinePost("/api/applications/{id:long}/items/bulk-check")]
    [Authorize(Policy = Policies.ApplicationOriginate)]
    public static async Task<Results<Ok<BulkItemCheckResult>, NotFound>> CheckBulkItems(
        long id, BulkItemCheckRequest request, HttpRequest http, IQuerySession session, IMessageBus bus,
        UnitScope scope, ApplicationReview review, CancellationToken ct)
    {
        var application = await LoadVisibleAsync(session, scope, id, ct);
        if (application is null) return TypedResults.NotFound();

        scope.EnsureWritable(application.OwnerUnitPath);
        EnsureEditableBy(scope, application);
        if (!application.IsEditable) throw new ConflictException("Массовое редактирование доступно в черновике заявления.");
        if (request.Document is not { } document || request.Targets is not { Count: > 0 } targets
            || targets.Any(target => target is null || target.Index < 0 || target.Index >= document.ItemList.Count
                || target.Characteristics is null || target.Characteristics.Any(string.IsNullOrWhiteSpace))
            || targets.Select(target => target.Index).Distinct().Count() != targets.Count)
        {
            throw new DomainException("Укажите изменяемые предметы заявления.");
        }

        var canReadSensitive = SensitiveDataMasking.CanReadSensitive(http.HttpContext, application.OwnerUnitPath);
        if (!canReadSensitive)
        {
            document = await SensitiveCharacteristics.KeepStoredAsync(bus, application.Document, document, ct);
            document = document with { Leaseback = application.Document.Leaseback, Collateral = application.Document.Collateral };
        }
        var check = await review.CheckAsync(application, ct, document,
            targets.ToDictionary(target => target.Index, target => target.Characteristics.Distinct(StringComparer.Ordinal).ToArray()));
        var prefixes = targets.Select(target => $"items[{target.Index}]").ToHashSet(StringComparer.Ordinal);
        var errors = check.Errors.Where(entry => prefixes.Contains(entry.Key.Split('.', 2)[0]))
            .ToDictionary(entry => entry.Key, entry => entry.Value);
        if (!canReadSensitive)
        {
            var sensitive = await SensitiveCharacteristics.CodesAsync(bus, document, ct);
            foreach (var target in targets)
            {
                if (document.ItemList[target.Index].SchemaVersionId is not { } schema || !sensitive.TryGetValue(schema, out var fields)) continue;
                foreach (var field in fields)
                {
                    var path = $"items[{target.Index}].characteristics.{field}";
                    if (errors.Remove(path))
                        errors[$"items[{target.Index}]"] = ["Проверьте обязательные данные с сотрудником, у которого есть доступ к ним."];
                }
            }
        }
        return TypedResults.Ok(new BulkItemCheckResult(errors));
    }

    // APP-6: the schedule of the form as it is on the screen, saved or not; nothing is stored.
    [WolverinePost("/api/applications/{id:long}/schedule")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<Results<Ok<SchedulePreviewDto>, NotFound>> Schedule(
        long id, SaveApplicationRequest request, IQuerySession session, IMessageBus bus, UnitScope scope, TimeProvider clock, CancellationToken ct)
    {
        var application = await LoadVisibleAsync(session, scope, id, ct);
        if (application is null)
        {
            return TypedResults.NotFound();
        }

        var errors = new FieldErrors();
        var document = application.Status == ApplicationStatus.Draft
            ? await PurchaseCurrencies.ResolveAsync(bus, request.Document ?? ApplicationDocument.Empty, application.Date, errors, ct)
            : application.Document;
        SchedulePreview.CheckInputs(document, errors);
        var product = await bus.InvokeAsync<ProductVersionSummary>(new GetProductVersionSummary(application.ProductVersionId), ct);
        ApplicationRules.CheckFormOptions(document, product.FormOptions, errors);
        PartySummary? client = null;
        if (document.Client?.PartyId is { } clientId)
        {
            var parties = await bus.InvokeAsync<PartySummaries>(new GetPartySummaries([clientId], scope.RequireViewer()), ct);
            client = parties.Parties.SingleOrDefault();
            if (client is null)
            {
                errors.Add("client.partyId", "Лицо не найдено или недоступно.");
            }
        }

        var terms = errors.Count == 0 ? ApplicationRules.ToProductTerms(document, application.Date, client) : null;
        if (terms is null)
        {
            throw new DomainValidationException("График не построить: заполните клиента, условия и стоимость предметов.", errors.ToDictionary());
        }

        var evaluation = await bus.InvokeAsync<ProductTermsEvaluation>(new EvaluateProductTerms(application.ProductVersionId, terms), ct);
        var start = Today(clock);
        var query = SchedulePreview.ToRequest(document, evaluation, product.Schedule, start, errors)
            ?? throw new DomainValidationException("График не построить: продукт не рассчитал ставку.", errors.ToDictionary());
        var schedule = await bus.InvokeAsync<PaymentSchedule>(query, ct);
        return TypedResults.Ok(new SchedulePreviewDto(
            start,
            schedule,
            query.Items.Select(i => i.AnnualRatePercent).ToList(),
            query.Type == ScheduleType.Seasonal ? product.Schedule.SeasonalCoefficients : null,
            product.Schedule.VatPercent,
            SchedulePreview.Warnings(evaluation)));
    }

    // APP-5: to review after the full check (APP-4). The deal takes it from here (DEAL-1): it tells the deal managers
    // and starts the review's clock.
    [WolverinePost("/api/applications/{id:long}/submit")]
    [Authorize(Policy = Policies.ApplicationOriginate)]
    public static Task<(Results<Ok<ApplicationDto>, NotFound>, OutgoingMessages)> Submit(
        long id, HttpRequest http, IDocumentSession session, ApplicationReview review, UnitScope scope, TimeProvider clock, CancellationToken ct) =>
        ChangeStatusAsync(id, http, session, scope, clock, ct, async (application, actor, now) =>
            {
                EnsureEditableBy(scope, application);
                var submitted = application.Submit(actor, now);
                var check = await review.CheckAsync(application, ct);
                if (!check.IsValid)
                {
                    var count = check.Errors.Values.Sum(v => v.Length);
                    throw new DomainValidationException($"Нельзя передать на рассмотрение: ошибок {count}.", check.Errors);
                }

                var today = Today(clock);
                var creditRoute = await session.Query<CreditRoute>()
                    .Where(r => r.ProductId == application.ProductId && r.Currency == application.Currency && r.EffectiveFrom <= today)
                    .OrderByDescending(r => r.EffectiveFrom).FirstOrDefaultAsync(ct);
                var valued = check.ValuedDocument!;
                return (submitted with { CreditRoute = creditRoute, ValuedItems = valued.ItemList }, new ApplicationSubmitted(
                    application.Id, application.Number, application.ClientId, application.ClientName, valued.TotalCost, application.Currency,
                    application.OwnerUnitPath, actor.Subject, actor.Name, now));
            });

    [WolverinePost("/api/applications/{id:long}/approve")]
    [OptionalBody<StatusActionRequest>]
    [Authorize(Policy = Policies.ApplicationApprove)]
    public static async Task<(Results<Ok<ApplicationDto>, NotFound>, OutgoingMessages)> Approve(
        long id, HttpRequest http, IDocumentSession session, UnitScope scope, TimeProvider clock, CancellationToken ct)
    {
        var request = await OptionalBody.ReadAsync<StatusActionRequest>(http, ct);
        return await ChangeStatusAsync(id, http, session, scope, clock, ct, (application, actor, now) =>
        {
            // ORG-21: the one who prepared the application does not approve it.
            SeparationOfDuties.Of(http.HttpContext).Ensure(
                actor.Subject, application.Authors, "Заявление одобряет не тот, кто его готовил: попросите другого менеджера по сделкам.");
            if (application.Credit.RequiresVote(application))
            {
                throw new ConflictException("Заявление требует оценки риска или решения кредитного комитета.");
            }
            return Task.FromResult<(object, object)>((
                application.Approve(actor, request?.Comment, now),
                new ApplicationApproved(application.Id, application.Number, application.ClientId, application.OwnerUnitId, now, actor.Subject, actor.Name)));
        });
    }

    [WolverinePost("/api/applications/{id:long}/reject")]
    [OptionalBody<StatusActionRequest>]
    [Authorize(Policy = Policies.ApplicationApprove)]
    public static async Task<(Results<Ok<ApplicationDto>, NotFound>, OutgoingMessages)> Reject(
        long id, HttpRequest http, IDocumentSession session, UnitScope scope, TimeProvider clock, CancellationToken ct)
    {
        var request = await OptionalBody.ReadAsync<StatusActionRequest>(http, ct);
        return await ChangeStatusAsync(id, http, session, scope, clock, ct, (application, actor, now) =>
            {
                if (application.Credit.Voting is not null)
                {
                    throw new ConflictException("Голосование открыто. Оформите решение через кредитный комитет.");
                }
                var rejected = application.Reject(actor, request?.Comment, now);
                return Task.FromResult<(object, object)>((
                    rejected,
                    new ApplicationRejected(application.Id, application.Number, rejected.Reason, false, actor.Subject, actor.Name, now)));
            });
    }

    [WolverinePost("/api/applications/{id:long}/withdraw")]
    [OptionalBody<StatusActionRequest>]
    [Authorize(Policy = Policies.ApplicationWrite)]
    public static async Task<(Results<Ok<ApplicationDto>, NotFound>, OutgoingMessages)> Withdraw(
        long id, HttpRequest http, IDocumentSession session, UnitScope scope, TimeProvider clock, CancellationToken ct)
    {
        var request = await OptionalBody.ReadAsync<StatusActionRequest>(http, ct);
        return await ChangeStatusAsync(id, http, session, scope, clock, ct, (application, actor, now) =>
            {
                var withdrawn = application.Withdraw(actor, request?.Comment, now);
                return Task.FromResult<(object, object)>((
                    withdrawn,
                    new ApplicationWithdrawn(application.Id, application.Number, withdrawn.Reason, false, actor.Subject, actor.Name, now)));
            });
    }

    // The workbook is read for preview only. Applying the column edits the form and uses the ordinary draft save.
    [WolverinePost("/api/applications/{id:long}/identifier-import-preview")]
    [Authorize(Policy = Policies.ApplicationOriginate)]
    public static async Task<Results<Ok<IReadOnlyList<XlsxImportSheet>>, NotFound>> PreviewIdentifierImport(
        long id, HttpRequest http, IQuerySession session, UnitScope scope, CancellationToken ct)
    {
        var application = await LoadVisibleAsync(session, scope, id, ct);
        if (application is null)
        {
            return TypedResults.NotFound();
        }

        scope.EnsureWritable(application.OwnerUnitPath);
        EnsureEditableBy(scope, application);
        if (!application.IsEditable)
        {
            throw new ConflictException("Заполнить идентификаторы можно в черновике заявления.");
        }

        await using var upload = await FileUpload.ReadAsync(http, 5 * 1024 * 1024, ct);
        if (upload.Kind != FileKind.Xlsx)
        {
            throw new DomainException("Выберите книгу Excel (.xlsx).");
        }

        try
        {
            await using var content = upload.OpenRead();
            return TypedResults.Ok(XlsxRows.ReadColumns(content, ct));
        }
        catch (InvalidDataException e)
        {
            throw new DomainException(e.Message);
        }
    }

    // CMN-2: an upload is a request of its own; the application links the file on the next save (APP-3).
    [WolverinePost("/api/applications/{id:long}/files")]
    [Authorize(Policy = Policies.ApplicationOriginate)]
    public static async Task<Results<Created<ApplicationFileDto>, NotFound>> UploadFile(
        long id, HttpRequest http, IDocumentSession session, IFileStorage storage,  UnitScope scope, TimeProvider clock, CancellationToken ct)
    {
        var current = await LoadVisibleAsync(session, scope, id, ct);
        if (current is null)
        {
            return TypedResults.NotFound();
        }

        EnsureEditableBy(scope, current);
        var actor = Author(http.HttpContext.User);
        await using var upload = await FileUpload.ReadAsync(http, FileLimits.MaxFileBytes, ct);

        // ORG-10: staff may mark a file internal; a partner never sees such files, so its own uploads are not.
        var isInternal = !scope.IsPartner && bool.TryParse(http.Query["internal"], out var flag) && flag;
        var attached = current.Attach(await session.NextIdAsync(OriginationModule.FileIdSequence, ct), upload.Name, upload.Kind, upload.Size, isInternal, actor, clock.GetUtcNow());

        // The object is stored before the stream is locked, so the lock is not held while the file travels to the
        // storage. The limits are checked again under the lock: concurrent uploads count the files one after another
        // and together never pass them. An upload that fails after the object is stored removes it again.
        await using (var content = upload.OpenRead())
        {
            await storage.PutAsync(attached.StorageKey, content, FileKinds.ContentType(attached.Kind), ct);
        }

        try
        {
            var stream = await session.Events.FetchForExclusiveWriting<Application>(current.StreamKey, ct);
            var locked = stream.Aggregate!;
            ApplicationFile.EnsureWithinLimits(locked.Files, upload.Size);
            if (!locked.IsEditable)
            {
                throw new ConflictException($"Заявление в статусе «{Application.Describe(locked.Status)}» не редактируется.");
            }

            stream.AppendOne(attached);
            await session.SaveChangesAsync(ct);
        }
        catch
        {
            await storage.DeleteAsync(attached.StorageKey, CancellationToken.None);
            throw;
        }

        return TypedResults.Created(
            $"/api/applications/{id}/files/{attached.FileId}",
            new ApplicationFileDto(attached.FileId, attached.Name, attached.Kind, attached.Size, attached.Internal, attached.At, attached.By.Name));
    }

    [WolverineGet("/api/applications/{id:long}/files/{fileId:long}")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<Results<FileStreamHttpResult, NotFound>> DownloadFile(
        long id, long fileId, IQuerySession session, IFileStorage storage, UnitScope scope, HttpContext http, CancellationToken ct)
    {
        // ORG-4: the file is as visible as its application.
        var application = await LoadVisibleAsync(session, scope, id, ct);
        var file = application?.Files.SingleOrDefault(f => f.Id == fileId);
        if (file is null || (file.Internal && scope.IsPartner))
        {
            return TypedResults.NotFound();
        }

        var content = await storage.OpenAsync(file.StorageKey, ct);
        SecurityLog.ProtectedResponse(http, "download", "application-file", id, fileId);
        return TypedResults.Stream(content, FileKinds.ContentType(file.Kind), file.Name);
    }

    /// <summary>
    /// Links the uploaded files the document names (their names come from the upload, not the client) and stores the
    /// computed characteristics (CHR-6, CHR-8).
    /// </summary>
    private static async Task<ApplicationDocument> ResolveDocumentAsync(
        IMessageBus bus, Application application, ApplicationDocument document, ApplicationFormOptions? options, CancellationToken ct)
    {
        if (application.CreatedByPartnerId is not null && (document.Leaseback is not null || document.Collateral is { Count: > 0 }))
        {
            throw new ForbiddenException("Возвратный лизинг и залоги оформляет сотрудник.");
        }
        var errors = new FieldErrors();
        ApplicationRules.CheckFormOptions(document, options, errors);
        if (errors.Count > 0) throw new DomainValidationException("Проверьте поля формы заявления.", errors.ToDictionary());

        var byId = application.Files.ToDictionary(f => f.Id);
        var links = new List<FileLink>();
        foreach (var link in document.FileList.DistinctBy(f => f.FileId))
        {
            if (!byId.TryGetValue(link.FileId, out var upload))
            {
                throw new DomainException($"Файл {link.FileId} не загружен в это заявление.");
            }

            links.Add(new FileLink(upload.Id, upload.Name, upload.Internal));
        }

        // CHR-6, CHR-8: computed characteristics are stored, those hidden by their condition are dropped.
        var items = new List<LeaseItem>();
        foreach (var item in document.ItemList)
        {
            if (item.SchemaVersionId is not { } schemaVersionId || item.Characteristics is not { } values)
            {
                items.Add(item);
                continue;
            }

            try
            {
                var resolved = await bus.InvokeAsync<ResolvedAssetValues>(new ResolveAssetValues(schemaVersionId, application.Date, (JsonObject)values.DeepClone()), ct);
                items.Add(item with { Characteristics = resolved.Values });
            }
            catch (DomainException)
            {
                // A draft may name a schema that is not published: the check reports it, the draft is saved as typed.
                items.Add(item);
            }
        }

        return await PurchaseCurrencies.ResolveAsync(bus,
            document with { Files = links, Items = items, Participants = document.ParticipantList }, application.Date, null, ct);
    }

    /// <summary>The client's current name, for the register.</summary>
    private static async Task<string?> ClientNameAsync(IMessageBus bus, UnitScope scope, ApplicationDocument document, CancellationToken ct)
    {
        if (document.Client?.PartyId is not { } clientId)
        {
            return null;
        }

        var parties = await bus.InvokeAsync<PartySummaries>(new GetPartySummaries([clientId], scope.RequireViewer()), ct);
        return parties.Parties.SingleOrDefault()?.DisplayName;
    }

    private static ApplicationDraftSaved DraftSaved(Application a, DateTimeOffset now) =>
        new(a.Id, a.ClientId, a.ClientName, a.TotalCost, a.Currency, now);

    private static async Task<Application?> LoadVisibleAsync(IQuerySession session, UnitScope scope, long id, CancellationToken ct)
    {
        var application = await session.LoadAsync<Application>(ModuleEventStore.StreamKey(id), ct);
        return application is not null && scope.Sees(application) ? application : null;
    }

    private static string ApplicationLock(long id) => $"application:{id.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>ORG-8: a partner sees the applications it takes part in, but edits only those it created as an agent.</summary>
    private static void EnsureEditableBy(UnitScope scope, Application application)
    {
        if (scope.IsPartner && application.CreatedByPartnerId != scope.PartnerId)
        {
            throw new ForbiddenException("Партнёр меняет только заявления, которые создал сам.");
        }
    }

    /// <summary>
    /// One step of APP-5: the decider returns the stream's event and the integration event; both commit with the
    /// stream's version checked, so two people pressing at once get one step and a 409.
    /// </summary>
    private static async Task<(Results<Ok<ApplicationDto>, NotFound>, OutgoingMessages)> ChangeStatusAsync(
        long id, HttpRequest http, IDocumentSession session, UnitScope scope, TimeProvider clock, CancellationToken ct,
        Func<Application, Actor, DateTimeOffset, Task<(object Event, object Message)>> decide)
    {
        var stream = await session.Events.FetchForWriting<Application>(ModuleEventStore.StreamKey(id), ct);
        if (stream.Aggregate is not { } application || !scope.Sees(application))
        {
            return (TypedResults.NotFound(), []);
        }

        scope.EnsureWritable(application.OwnerUnitPath);

        if (ExpectedVersion(http, required: false) is { } expected)
        {
            application.EnsureVersion(expected);
        }

        var (change, message) = await decide(application, Author(http.HttpContext.User), clock.GetUtcNow());
        stream.AppendOne(change);
        var next = application.After(change);
        var logger = http.HttpContext.RequestServices.GetRequiredService<ILogger<Application>>();
        OriginationLog.StatusChanged(logger, next.Number, next.Id, application.Status.ToString(), next.Status.ToString());
        return (TypedResults.Ok(await ToDtoAsync(next, http.HttpContext.Response, ct)), [message]);
    }

    private static async Task<ApplicationDto> ToDtoAsync(Application application, HttpResponse response, CancellationToken ct)
    {
        response.Headers.ETag = $"\"{application.DocumentVersion.ToString(CultureInfo.InvariantCulture)}\"";

        // ORG-10: a partner sees neither internal files nor links to them.
        var http = response.HttpContext;
        var scope = http.RequestServices.GetRequiredService<UnitScope>();
        var dto = (scope.IsPartner ? ApplicationDto.ForPartner(application) : ApplicationDto.From(application)) with
        {
            Actions = ActionsOf(application, http, scope),
        };

        // ORG-9: values of sensitive characteristics are masked without pii.read.
        return SensitiveDataMasking.CanReadSensitive(http, application.OwnerUnitPath)
            ? dto
            : dto with { Document = await SensitiveCharacteristics.MaskAsync(http.RequestServices.GetRequiredService<IMessageBus>(),
                dto.Document with { Leaseback = null, Collateral = null }, ct) };
    }

    /// <summary>ORG-20: the steps the endpoints below would accept from the caller now.</summary>
    private static IReadOnlyList<ApplicationAction> ActionsOf(Application application, HttpContext http, UnitScope scope)
    {
        var path = application.OwnerUnitPath;
        var editable = application.IsEditable && RecordActions.May(http, Policies.ApplicationOriginate, path)
            && (!scope.IsPartner || application.CreatedByPartnerId == scope.PartnerId);
        var deciding = RecordActions.May(http, Policies.ApplicationApprove, path);
        var withdrawing = RecordActions.May(http, Policies.ApplicationWrite, path);
        var concluding = RecordActions.May(http, Policies.ContractConclude, path);
        var status = application.Status;
        return RecordActions.Of(
            (ApplicationAction.Edit, editable),
            (ApplicationAction.Submit, editable),
            (ApplicationAction.Approve, deciding && status == ApplicationStatus.UnderReview && !application.Credit.RequiresVote(application)
                && SeparationOfDuties.Of(http).Allows(CallerAccess.Of(http).Subject, application.Authors)),
            (ApplicationAction.Reject, deciding && status == ApplicationStatus.UnderReview && application.Credit.Voting is null),
            (ApplicationAction.Withdraw, withdrawing && status is ApplicationStatus.Draft or ApplicationStatus.UnderReview or ApplicationStatus.Approved),
            (ApplicationAction.Conclude, concluding && status == ApplicationStatus.Approved));
    }

    /// <summary>APP-3: the version from <c>If-Match: "7"</c>.</summary>
    private static int? ExpectedVersion(HttpRequest http, bool required)
    {
        var header = http.Headers.IfMatch.ToString().Trim();
        if (header.StartsWith("W/", StringComparison.Ordinal))
        {
            header = header[2..];
        }

        if (int.TryParse(header.Trim('"'), NumberStyles.None, CultureInfo.InvariantCulture, out var version))
        {
            return version;
        }

        return required
            ? throw new DomainException("Не передана версия заявления (заголовок If-Match): без неё нельзя проверить, что его не изменили.")
            : null;
    }

    private static Actor Author(ClaimsPrincipal user) =>
        new(user.FindFirst("sub")?.Value, user.FindFirst("name")?.Value ?? user.Identity?.Name);

    private static DateOnly Today(TimeProvider clock) => DateOnly.FromDateTime(clock.GetLocalNow().Date);

    private static string Capitalize(string text) => string.Concat(char.ToUpperInvariant(text[0]).ToString(), text[1..]);
}
