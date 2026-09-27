using System.Globalization;
using System.Linq.Expressions;
using System.Security.Claims;
using System.Text.Json.Nodes;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Documents;
using LeaseCore.Infrastructure.Files;
using LeaseCore.Infrastructure.Notifications;
using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Security;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Infrastructure.Web;
using LeaseCore.Origination.Checking;
using LeaseCore.Origination.Contracts;
using LeaseCore.Origination.Domain;
using LeaseCore.Origination.Persistence;
using LeaseCore.Parties.Contracts;
using LeaseCore.Products.Contracts;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wolverine;
using Wolverine.EntityFrameworkCore;

namespace LeaseCore.Origination.Endpoints;

/// <summary>
/// APP-1–5 and CMN-2. Visibility (ORG-4) comes from the global filter on applications: an invisible application is a
/// 404, and so are its files. Every change carries the version the client read (APP-3) in <c>If-Match</c>.
/// </summary>
internal static class ApplicationEndpoints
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

    private static readonly Expression<Func<Application, ApplicationListItem>> ListItem = a => new ApplicationListItem(
        a.Id, a.Number, a.Date, a.Status, a.ProductId, a.ProductName, a.ProductVersionNumber, a.ClientId, a.ClientName,
        a.TotalCost, a.Currency, a.OwnerUnitId, a.UpdatedAt);

    private static readonly Dictionary<ApplicationStatus, string> StatusLabels = new()
    {
        [ApplicationStatus.Draft] = "Черновик",
        [ApplicationStatus.UnderReview] = "На рассмотрении",
        [ApplicationStatus.Approved] = "Одобрено",
        [ApplicationStatus.Rejected] = "Отклонено",
        [ApplicationStatus.Contracted] = "Договор заключён",
        [ApplicationStatus.Withdrawn] = "Отозвано клиентом",
    };

    private static readonly XlsxExport<ApplicationListItem> Export = new XlsxExport<ApplicationListItem>()
        .Column("Номер", a => a.Number, width: 18)
        .Column("Дата", a => a.Date, XlsxFormat.Date, 12)
        .Column("Статус", a => a.Status, s => StatusLabels.GetValueOrDefault(s, s.ToString()), width: 18)
        .Column("Продукт", a => a.ProductName, width: 28)
        .Column("Версия продукта", a => a.ProductVersionNumber, XlsxFormat.Integer, 10)
        .Column("Клиент", a => a.ClientName, width: 36)
        .Column("Стоимость", a => a.TotalCost, XlsxFormat.Money, 16)
        .Column("Валюта", a => a.Currency, width: 8)
        .Column("Изменено", a => a.UpdatedAt, XlsxFormat.DateTime, 17);

    /// <summary>The register's stage cards (вне ТЗ): an application without a contract yet, or one that left the way.</summary>
    private static readonly ApplicationStatus[] OpenStatuses = [ApplicationStatus.Draft, ApplicationStatus.UnderReview, ApplicationStatus.Approved];

    private static readonly ApplicationStatus[] ClosedStatuses = [ApplicationStatus.Rejected, ApplicationStatus.Withdrawn];

    /// <summary>SRC-1: the register's filters, shared by the page and the export.</summary>
    private static IQueryable<Application> Filter(
        IQueryable<Application> query, string? number, string? client, long? productId, ApplicationStatus? status, long? clientId = null,
        string? stage = null)
    {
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
            query = query.Where(a => EF.Functions.ILike(a.Number, $"%{number.Trim()}%"));
        }

        if (!string.IsNullOrWhiteSpace(client))
        {
            query = query.Where(a => a.ClientName != null && EF.Functions.ILike(a.ClientName, $"%{client.Trim()}%"));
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

    public static void Map(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/applications").WithTags("Origination");

        group.MapGet("/", async (
                OriginationDbContext db, string? number, string? client, long? productId, ApplicationStatus? status, string? stage, long? clientId,
                string? sort, bool? desc, int? page, int? pageSize, CancellationToken ct) =>
            {
                var size = Math.Clamp(pageSize ?? 50, 1, 200);
                var current = Math.Max(page ?? 1, 1);
                var query = Filter(db.Applications.AsNoTracking(), number, client, productId, status, clientId, stage);
                var total = await query.CountAsync(ct);
                var items = await Sort(query, sort, desc ?? true)
                    .Skip((current - 1) * size)
                    .Take(size)
                    .Select(ListItem)
                    .ToListAsync(ct);
                return new PagedResult<ApplicationListItem>(items, total, current, size);
            })
            .RequireAuthorization(Policies.Workspace);

        // The register's stage cards (вне ТЗ): how many visible applications each status holds under the other filters.
        group.MapGet("/stages", async (OriginationDbContext db, string? number, string? client, long? productId, CancellationToken ct) =>
            {
                var counts = await Filter(db.Applications.AsNoTracking(), number, client, productId, status: null)
                    .GroupBy(a => a.Status)
                    .Select(g => new { Status = g.Key, Count = g.Count() })
                    .ToDictionaryAsync(g => g.Status, g => g.Count, ct);
                return Enum.GetValues<ApplicationStatus>().Select(s => new ApplicationStageCount(s, counts.GetValueOrDefault(s))).ToList();
            })
            .RequireAuthorization(Policies.Workspace);

        // SRC-4: the register with the same filters and order, as xlsx.
        group.MapGet("/export", async (
                OriginationDbContext db, string? number, string? client, long? productId, ApplicationStatus? status, string? stage, string? sort,
                bool? desc, HttpContext http, TimeProvider clock, CancellationToken ct) =>
            {
                var rows = await Sort(Filter(db.Applications.AsNoTracking(), number, client, productId, status, stage: stage), sort, desc ?? true)
                    .Take(XlsxExport<ApplicationListItem>.MaxRows)
                    .Select(ListItem)
                    .ToListAsync(ct);
                return Export.File(http, "Заявления", rows, Today(clock));
            })
            .RequireAuthorization(Policies.Workspace);

        group.MapGet("/{id:long}", async Task<Results<Ok<ApplicationDto>, NotFound>> (
                long id, OriginationDbContext db, HttpResponse response, CancellationToken ct) =>
            {
                var application = await db.Applications.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, ct);
                return application is null ? TypedResults.NotFound() : TypedResults.Ok(await ToDtoAsync(db, application, response, ct));
            })
            .RequireAuthorization(Policies.Workspace);

        // APP-1: the application takes the product version in force today and keeps it.
        group.MapPost("/", async (
                CreateApplicationRequest request, OriginationDbContext db, IMessageBus bus, UnitScope scope, IFileStorage storage,
                ILogger<Application> logger, TimeProvider clock, ClaimsPrincipal user, HttpResponse response, CancellationToken ct) =>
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
                var application = Application.Create(
                    await db.NextNumberAsync(today, ct), product.ProductId, product.ProductName, versionId, product.Number, today, unitId, unitPath,
                    Author(user), clock.GetUtcNow(), scope.PartnerId);
                db.Applications.Add(application);
                await db.SaveChangesAsync(ct);
                OriginationLog.Created(logger, application.Number, application.Id, application.ProductId, application.ProductVersionNumber);

                if (request.Document is { } document)
                {
                    await SaveDocumentAsync(db, bus, scope, storage, logger, application, document, clock, ct);
                }

                return TypedResults.Created($"/api/applications/{application.Id}", await ToDtoAsync(db, application, response, ct));
            })
            .RequireAuthorization(Policies.Origination);

        // APP-3: the whole document in one request; APP-4: a draft is saved incomplete.
        group.MapPut("/{id:long}", async Task<Results<Ok<ApplicationDto>, NotFound>> (
                long id, SaveApplicationRequest request, HttpRequest http, OriginationDbContext db, IMessageBus bus, UnitScope scope,
                IFileStorage storage, ILogger<Application> logger, TimeProvider clock, CancellationToken ct) =>
            {
                var application = await db.Applications.SingleOrDefaultAsync(a => a.Id == id, ct);
                if (application is null)
                {
                    return TypedResults.NotFound();
                }

                EnsureEditableBy(scope, application);
                await EditLocks.EnsureNotLockedByOtherAsync(db, ApplicationLock(id), http.HttpContext.User.FindFirst("sub")?.Value, clock.GetUtcNow(), ct);
                application.EnsureVersion(ExpectedVersion(http, required: true)!.Value);
                var document = request.Document ?? ApplicationDocument.Empty;
                if (!SensitiveDataMasking.CanReadSensitive(http.HttpContext))
                {
                    document = await SensitiveCharacteristics.KeepStoredAsync(bus, application.Document, document, ct);
                }

                await SaveDocumentAsync(db, bus, scope, storage, logger, application, document, clock, ct);
                return TypedResults.Ok(await ToDtoAsync(db, application, http.HttpContext.Response, ct));
            })
            .RequireAuthorization(Policies.Origination);

        // APP-7: who is editing the application; the lock lives five minutes and the form extends it while open.
        group.MapGet("/{id:long}/lock", async Task<Results<Ok<EditLockState>, NoContent, NotFound>> (
                long id, OriginationDbContext db, TimeProvider clock, ClaimsPrincipal user, CancellationToken ct) =>
            {
                if (!await db.Applications.AnyAsync(a => a.Id == id, ct))
                {
                    return TypedResults.NotFound();
                }

                return await EditLocks.GetAsync(db, ApplicationLock(id), user.FindFirst("sub")?.Value, clock.GetUtcNow(), ct) is { } state
                    ? TypedResults.Ok(state)
                    : TypedResults.NoContent();
            })
            .RequireAuthorization(Policies.Workspace);

        group.MapPost("/{id:long}/lock", async Task<Results<Ok<EditLockState>, NotFound>> (
                long id, bool? force, OriginationDbContext db, UnitScope scope, TimeProvider clock, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var application = await db.Applications.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, ct);
                if (application is null)
                {
                    return TypedResults.NotFound();
                }

                EnsureEditableBy(scope, application);
                var author = Author(user);
                return TypedResults.Ok(await EditLocks.AcquireAsync(db, ApplicationLock(id), author.Subject ?? "?", author.Name ?? "?", clock.GetUtcNow(), force == true, ct));
            })
            .RequireAuthorization(Policies.Origination);

        group.MapDelete("/{id:long}/lock", async (long id, OriginationDbContext db, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await EditLocks.ReleaseAsync(db, ApplicationLock(id), user.FindFirst("sub")?.Value ?? "?", ct);
                return TypedResults.NoContent();
            })
            .RequireAuthorization(Policies.Origination);

        // APP-4: what would stop the application from going to review, and the product's terms for it.
        group.MapPost("/{id:long}/check", async Task<Results<Ok<ApplicationCheckDto>, NotFound>> (
                long id, OriginationDbContext db, ApplicationReview review, CancellationToken ct) =>
            {
                var application = await db.Applications.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, ct);
                return application is null ? TypedResults.NotFound() : TypedResults.Ok(ApplicationCheckDto.From(await review.CheckAsync(application, ct)));
            })
            .RequireAuthorization(Policies.Workspace);

        // APP-6: the schedule of the form as it is on the screen, saved or not; nothing is stored.
        group.MapPost("/{id:long}/schedule", async Task<Results<Ok<SchedulePreviewDto>, NotFound>> (
                long id, SaveApplicationRequest request, OriginationDbContext db, IMessageBus bus, UnitScope scope, TimeProvider clock,
                CancellationToken ct) =>
            {
                var application = await db.Applications.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, ct);
                if (application is null)
                {
                    return TypedResults.NotFound();
                }

                var document = request.Document ?? ApplicationDocument.Empty;
                var errors = new FieldErrors();
                SchedulePreview.CheckInputs(document, errors);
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
                var product = await bus.InvokeAsync<ProductVersionSummary>(new GetProductVersionSummary(application.ProductVersionId), ct);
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
            })
            .RequireAuthorization(Policies.Workspace);

        // CMN-4: the deal managers of the unit and above hear about it, with the status in one transaction (outbox).
        group.MapPost("/{id:long}/submit", (
                long id, HttpRequest http, IDbContextOutbox<OriginationDbContext> outbox, ApplicationReview review, UnitScope scope, TimeProvider clock,
                CancellationToken ct) =>
                ChangeStatusAsync(id, http, outbox.DbContext, clock, ct, async (application, actor, now) =>
                {
                    EnsureEditableBy(scope, application);
                    if (!application.IsEditable)
                    {
                        throw new ConflictException($"Заявление уже в статусе «{Application.Describe(application.Status)}».");
                    }

                    var check = await review.CheckAsync(application, ct);
                    if (!check.IsValid)
                    {
                        var count = check.Errors.Values.Sum(v => v.Length);
                        throw new DomainValidationException($"Нельзя передать на рассмотрение: ошибок {count}.", check.Errors);
                    }

                    application.Submit(actor, now);
                    await outbox.PublishAsync(new Notify(
                        NotificationKind.ApplicationUnderReview,
                        $"application:{application.Id}:review:{now.ToUnixTimeMilliseconds()}",
                        $"Заявление № {application.Number} на рассмотрении",
                        string.Join(" · ", new[] { application.ClientName, application.ProductName, actor.Name is { } name ? $"передал {name}" : null }.OfType<string>()),
                        $"/applications/{application.Id}",
                        [Roles.DealManager],
                        application.OwnerUnitPath.ToString(),
                        actor.Subject,
                        now));
                }, save: outbox.SaveChangesAndFlushMessagesAsync))
            .RequireAuthorization(Policies.Origination);

        // The status and ApplicationApproved are one transaction: the event leaves the outbox only if the approval is saved.
        group.MapPost("/{id:long}/approve", (
                long id, StatusActionRequest? request, HttpRequest http, IDbContextOutbox<OriginationDbContext> outbox, TimeProvider clock,
                CancellationToken ct) =>
                ChangeStatusAsync(id, http, outbox.DbContext, clock, ct, async (application, actor, now) =>
                {
                    application.Approve(actor, request?.Comment, now);
                    await outbox.PublishAsync(new ApplicationApproved(application.Id, application.Number, application.ClientId, application.OwnerUnitId, now));
                }, save: outbox.SaveChangesAndFlushMessagesAsync))
            .RequireAuthorization(Policies.DealManager);

        group.MapPost("/{id:long}/reject", (long id, StatusActionRequest? request, HttpRequest http, OriginationDbContext db, TimeProvider clock, CancellationToken ct) =>
                ChangeStatusAsync(id, http, db, clock, ct, (application, actor, now) =>
                {
                    application.Reject(actor, request?.Comment ?? string.Empty, now);
                    return Task.CompletedTask;
                }))
            .RequireAuthorization(Policies.DealManager);

        group.MapPost("/{id:long}/withdraw", (long id, StatusActionRequest? request, HttpRequest http, OriginationDbContext db, TimeProvider clock, CancellationToken ct) =>
                ChangeStatusAsync(id, http, db, clock, ct, (application, actor, now) =>
                {
                    application.Withdraw(actor, request?.Comment, now);
                    return Task.CompletedTask;
                }))
            .RequireAuthorization(Policies.DealManager);

        // CMN-2: an upload is a request of its own; the application links the file on the next save (APP-3).
        group.MapPost("/{id:long}/files", async Task<Results<Created<ApplicationFileDto>, NotFound>> (
                long id, HttpRequest http, OriginationDbContext db, IFileStorage storage, UnitScope scope, TimeProvider clock, CancellationToken ct) =>
            {
                var application = await db.Applications.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id, ct);
                if (application is null)
                {
                    return TypedResults.NotFound();
                }

                EnsureEditableBy(scope, application);

                if (!application.IsEditable)
                {
                    throw new ConflictException($"Заявление в статусе «{Application.Describe(application.Status)}» не редактируется.");
                }

                await using var upload = await FileUpload.ReadAsync(http, FileLimits.MaxFileBytes, ct);

                // ORG-10: staff may mark a file internal; a partner never sees such files, so its own uploads are not.
                var isInternal = !scope.IsPartner && bool.TryParse(http.Query["internal"], out var flag) && flag;
                var file = ApplicationFile.Create(id, upload.Name, upload.Kind, upload.Size, isInternal, Author(http.HttpContext.User), clock.GetUtcNow());

                // The limits are checked under the application's lock, and the object is stored before it, so the lock
                // is not held while the file travels to the storage; a file over the limits is removed again.
                await using (var content = upload.OpenRead())
                {
                    await storage.PutAsync(file.StorageKey, content, FileKinds.ContentType(file.Kind), ct);
                }

                try
                {
                    await using var transaction = await db.Database.BeginTransactionAsync(ct);
                    await db.LockApplicationAsync(id, ct);
                    var existing = await db.Files.Where(f => f.ApplicationId == id).ToListAsync(ct);
                    ApplicationFile.EnsureWithinLimits(existing, upload.Size);
                    db.Files.Add(file);
                    await db.SaveChangesAsync(ct);
                    await transaction.CommitAsync(ct);
                }
                catch
                {
                    await storage.DeleteAsync(file.StorageKey, CancellationToken.None);
                    throw;
                }
                return TypedResults.Created(
                    $"/api/applications/{id}/files/{file.Id}",
                    new ApplicationFileDto(file.Id, file.Name, file.Kind, file.Size, file.Internal, file.UploadedAt, file.UploadedByName));
            })
            .RequireAuthorization(Policies.Origination)
            .DisableAntiforgery();

        group.MapGet("/{id:long}/files/{fileId:long}", async Task<Results<FileStreamHttpResult, NotFound>> (
                long id, long fileId, OriginationDbContext db, IFileStorage storage, UnitScope scope, CancellationToken ct) =>
            {
                // ORG-4: the file is as visible as its application.
                if (!await db.Applications.AnyAsync(a => a.Id == id, ct))
                {
                    return TypedResults.NotFound();
                }

                var file = await db.Files.AsNoTracking().SingleOrDefaultAsync(f => f.Id == fileId && f.ApplicationId == id, ct);
                if (file is null || (file.Internal && scope.IsPartner))
                {
                    return TypedResults.NotFound();
                }

                var content = await storage.OpenAsync(file.StorageKey, ct);
                return TypedResults.Stream(content, FileKinds.ContentType(file.Kind), file.Name);
            })
            .RequireAuthorization(Policies.Workspace);
    }

    /// <summary>
    /// Links the uploaded files the document names (their names come from the upload, not the client), stores the
    /// client's current name for the register, and drops the uploads the document no longer links.
    /// </summary>
    private static async Task SaveDocumentAsync(
        OriginationDbContext db, IMessageBus bus, UnitScope scope, IFileStorage storage, ILogger logger, Application application,
        ApplicationDocument document, TimeProvider clock, CancellationToken ct)
    {
        var uploads = await db.Files.Where(f => f.ApplicationId == application.Id).ToListAsync(ct);
        var byId = uploads.ToDictionary(f => f.Id);
        var links = new List<FileLink>();
        foreach (var link in document.FileList.DistinctBy(f => f.FileId))
        {
            if (!byId.TryGetValue(link.FileId, out var upload))
            {
                throw new DomainException($"Файл {link.FileId} не загружен в это заявление.");
            }

            links.Add(new FileLink(upload.Id, upload.Name, upload.Internal));
        }

        string? clientName = null;
        if (document.Client?.PartyId is { } clientId)
        {
            var parties = await bus.InvokeAsync<PartySummaries>(new GetPartySummaries([clientId], scope.RequireViewer()), ct);
            clientName = parties.Parties.SingleOrDefault()?.DisplayName;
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

        application.Save(document with { Files = links, Items = items, Participants = document.ParticipantList }, clientName, clock.GetUtcNow());
        var dropped = uploads.Where(f => links.All(l => l.FileId != f.Id)).ToList();
        db.Files.RemoveRange(dropped);
        await db.SaveChangesAsync(ct);

        foreach (var file in dropped)
        {
            try
            {
                await storage.DeleteAsync(file.StorageKey, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // The row is gone, so nothing refers to the object any more; an orphan in the bucket is harmless.
                logger.LogWarning(e, "Could not delete file {Key} from storage", file.StorageKey);
            }
        }
    }

    /// <summary>ORG-8: a partner sees the applications it takes part in, but edits only those it created as an agent.</summary>
    private static string ApplicationLock(long id) => $"application:{id.ToString(CultureInfo.InvariantCulture)}";

    private static void EnsureEditableBy(UnitScope scope, Application application)
    {
        if (scope.IsPartner && application.CreatedByPartnerId != scope.PartnerId)
        {
            throw new ForbiddenException("Партнёр меняет только заявления, которые создал сам.");
        }
    }

    private static async Task<IResult> ChangeStatusAsync(
        long id, HttpRequest http, OriginationDbContext db, TimeProvider clock, CancellationToken ct, Func<Application, Actor, DateTimeOffset, Task> change,
        Func<CancellationToken, Task>? save = null)
    {
        var application = await db.Applications.SingleOrDefaultAsync(a => a.Id == id, ct);
        if (application is null)
        {
            return TypedResults.NotFound();
        }

        if (ExpectedVersion(http, required: false) is { } expected)
        {
            application.EnsureVersion(expected);
        }

        var from = application.Status;
        await change(application, Author(http.HttpContext.User), clock.GetUtcNow());
        await (save ?? (token => db.SaveChangesAsync(token)))(ct);
        if (application.Status != from)
        {
            var logger = http.HttpContext.RequestServices.GetRequiredService<ILogger<Application>>();
            OriginationLog.StatusChanged(logger, application.Number, application.Id, from.ToString(), application.Status.ToString());
        }

        return TypedResults.Ok(await ToDtoAsync(db, application, http.HttpContext.Response, ct));
    }

    private static async Task<ApplicationDto> ToDtoAsync(OriginationDbContext db, Application application, HttpResponse response, CancellationToken ct)
    {
        response.Headers.ETag = $"\"{application.Version.ToString(CultureInfo.InvariantCulture)}\"";
        var files = await db.Files.AsNoTracking().Where(f => f.ApplicationId == application.Id).ToListAsync(ct);

        // ORG-10: a partner sees neither internal files nor links to them.
        var http = response.HttpContext;
        var scope = http.RequestServices.GetRequiredService<UnitScope>();
        var dto = scope.IsPartner ? ApplicationDto.ForPartner(application, files) : ApplicationDto.From(application, files);

        // ORG-9: values of sensitive characteristics are masked without pii.read.
        return SensitiveDataMasking.CanReadSensitive(http)
            ? dto
            : dto with { Document = await SensitiveCharacteristics.MaskAsync(http.RequestServices.GetRequiredService<IMessageBus>(), dto.Document, ct) };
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
}
