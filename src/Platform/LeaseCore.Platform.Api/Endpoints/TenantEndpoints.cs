using LeaseCore.Platform.Api.Backups;
using LeaseCore.Platform.Api.Clusters;
using LeaseCore.Platform.Api.Domain;
using LeaseCore.Platform.Api.Persistence;
using LeaseCore.Platform.Api.Provisioning;
using LeaseCore.Platform.Api.Security;
using LeaseCore.Platform.Contracts;
using LeaseCore.SharedKernel.Errors;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Wolverine;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Platform.Api.Endpoints;

/// <summary>
/// The companies of the platform (T1–T9 of the design): the list, the card, a new company and its preparation, its
/// status, plan and functions. Every change is a line of the journal and a <see cref="TenantChanged"/> to LeaseCore,
/// in the transaction of the catalog.
/// </summary>
[Tags("Tenants")]
public static class TenantEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/tenants")]
    [Authorize(Policy = PlatformPolicies.Read)]
    public static async Task<Ok<List<TenantRowDto>>> List(string? q, TenantStatus? status, string? plan, PlatformDbContext db, CancellationToken ct)
    {
        var tenants = db.Tenants.AsNoTracking().Where(t => t.Status != TenantStatus.Deleted);
        if (status is { } s)
        {
            tenants = tenants.Where(t => t.Status == s);
        }

        if (!string.IsNullOrWhiteSpace(plan))
        {
            tenants = tenants.Where(t => t.PlanCode == plan);
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var pattern = $"%{q.Trim()}%";
            tenants = tenants.Where(t => EF.Functions.ILike(t.Name, pattern) || EF.Functions.ILike(t.Id, pattern));
        }

        var rows = await tenants.OrderBy(t => t.Name).ToListAsync(ct);
        var plans = await db.Plans.AsNoTracking().ToDictionaryAsync(p => p.Code, ct);
        var ids = rows.Select(t => t.Id).ToList();
        var provisioning = await db.Provisionings.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, ct);
        return TypedResults.Ok(rows.Select(t => TenantRowDto.From(t, plans[t.PlanCode], provisioning.GetValueOrDefault(t.Id))).ToList());
    }

    [NonTransactional]
    [WolverineGet("/api/tenants/{id}")]
    [Authorize(Policy = PlatformPolicies.Read)]
    public static async Task<Results<Ok<TenantCardDto>, NotFound>> Get(
        string id, PlatformDbContext db, IConfiguration configuration, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        var tenant = await db.Tenants.AsNoTracking().SingleOrDefaultAsync(t => t.Id == id, ct);
        return tenant is null ? TypedResults.NotFound() : TypedResults.Ok(await CardAsync(tenant, db, configuration, http, clock, ct));
    }

    [WolverinePost("/api/tenants")]
    [Authorize(Policy = PlatformPolicies.ManageTenants)]
    public static async Task<(Created<TenantRowDto>, OutgoingMessages)> Create(
        CreateTenantRequest request, PlatformDbContext db, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        if (await db.Tenants.AnyAsync(t => t.Id == request.Id, ct))
        {
            throw new ConflictException($"Код {request.Id} уже занят.");
        }

        if (await db.Tenants.AnyAsync(t => t.Name == request.Name.Trim(), ct))
        {
            throw new ConflictException($"Арендатор «{request.Name.Trim()}» уже есть.");
        }

        var plan = await PlanAsync(db, request.Plan, ct);
        plan.EnsureOnSale();
        var cluster = await PlaceAsync(db, ct);
        var admin = request.Administrator;
        var now = clock.GetUtcNow();
        var tenant = Tenant.Register(
            request.Id, request.Name, plan, new TenantAdministrator(admin.Email, admin.LastName, admin.FirstName, admin.MiddleName, admin.PersonnelNumber), now, http.Actor(),
            cluster.Id);
        db.Tenants.Add(tenant);
        db.Journal.Add(JournalEntry.Write(now, http.Actor(), tenant.Id, "tenant.created", $"Создан арендатор «{tenant.Name}», тариф {plan.Name}, администратор {tenant.AdminEmail}, кластер {cluster.Id}"));

        // The saga starts once the record is committed: the database, the organization, then LeaseCore.
        return (
            TypedResults.Created($"/api/tenants/{tenant.Id}", TenantRowDto.From(tenant, plan, null)),
            [new StartTenantProvisioning(tenant.Id)]);
    }

    [WolverinePut("/api/tenants/{id}")]
    [Authorize(Policy = PlatformPolicies.ManageTenants)]
    public static async Task<(Ok<TenantRowDto>, OutgoingMessages)> Rename(
        string id, RenameTenantRequest request, PlatformDbContext db, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        var tenant = await TenantAsync(db, id, ct);
        var before = tenant.Name;
        tenant.Rename(request.Name);
        db.Journal.Add(JournalEntry.Write(clock.GetUtcNow(), http.Actor(), id, "tenant.renamed", $"«{before}» → «{tenant.Name}»"));
        return await ChangedAsync(tenant, db, ct);
    }

    [WolverinePost("/api/tenants/{id}/status")]
    [Authorize(Policy = PlatformPolicies.ManageTenants)]
    public static async Task<(Ok<TenantRowDto>, OutgoingMessages)> ChangeStatus(
        string id, ChangeStatusRequest request, PlatformDbContext db, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        var tenant = await TenantAsync(db, id, ct);
        if (!TenantLifecycle.ManualFrom(tenant.Status).Contains(request.Status))
        {
            throw new DomainException(
                $"Арендатора в статусе {TenantLifecycle.Title(tenant.Status)} нельзя перевести в {TenantLifecycle.Title(request.Status)}.");
        }

        var from = tenant.Status;
        var now = clock.GetUtcNow();
        tenant.Move(request.Status, request.Reason, now, http.Actor(), DateOnly.FromDateTime(clock.GetLocalNow().DateTime));
        db.Journal.Add(JournalEntry.Write(
            now, http.Actor(), id, "tenant.status",
            $"{TenantLifecycle.Title(from)} → {TenantLifecycle.Title(tenant.Status)}{(tenant.Reason is null ? string.Empty : $": {tenant.Reason}")}"));
        return await ChangedAsync(tenant, db, ct);
    }

    [WolverinePost("/api/tenants/{id}/plan")]
    [Authorize(Policy = PlatformPolicies.Subscriptions)]
    public static async Task<(Ok<TenantRowDto>, OutgoingMessages)> ChangePlan(
        string id, ChangePlanRequest request, PlatformDbContext db, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        var tenant = await TenantAsync(db, id, ct);
        var before = await PlanAsync(db, tenant.PlanCode, ct);
        var plan = await PlanAsync(db, request.Plan, ct);
        if (plan.Code != before.Code)
        {
            plan.EnsureOnSale();
        }

        var oldMonthly = tenant.MonthlyAmount(before);
        tenant.ChangePlan(plan);
        var now = clock.GetUtcNow();
        db.Journal.Add(JournalEntry.Write(now, http.Actor(), id, "tenant.plan", $"Тариф {before.Name} → {plan.Name}"));
        await SurchargeAsync(db, tenant, $"Доплата за тариф «{plan.Name}»", oldMonthly, tenant.MonthlyAmount(plan), now, http.Actor(), clock, ct);
        return await ChangedAsync(tenant, db, ct);
    }

    [WolverinePost("/api/tenants/{id}/features")]
    [Authorize(Policy = PlatformPolicies.Subscriptions)]
    public static async Task<(Ok<TenantRowDto>, OutgoingMessages)> AddFeature(
        string id, AddFeatureRequest request, PlatformDbContext db, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        var tenant = await TenantAsync(db, id, ct);
        var plan = await PlanAsync(db, tenant.PlanCode, ct);
        var now = clock.GetUtcNow();
        var oldMonthly = tenant.MonthlyAmount(plan);
        tenant.AddExtra(plan, request.Feature, request.Kind, request.Reason, now, http.Actor());
        var name = FeatureCatalog.Find(request.Feature)?.Name ?? request.Feature;
        await SurchargeAsync(db, tenant, $"Функция «{name}»", oldMonthly, tenant.MonthlyAmount(plan), now, http.Actor(), clock, ct);
        db.Journal.Add(JournalEntry.Write(now, http.Actor(), id, "tenant.feature", request.Kind switch
        {
            ExtraKind.AddOn => $"Докуплена функция «{name}»",
            ExtraKind.Grant => $"Функция «{name}» дана исключением: {request.Reason}",
            _ => $"Функция «{name}» отключена исключением: {request.Reason}",
        }));
        return await ChangedAsync(tenant, db, ct);
    }

    [WolverineDelete("/api/tenants/{id}/features/{feature}")]
    [Authorize(Policy = PlatformPolicies.Subscriptions)]
    public static async Task<(Ok<TenantRowDto>, OutgoingMessages)> RemoveFeature(
        string id, string feature, PlatformDbContext db, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        var tenant = await TenantAsync(db, id, ct);
        var plan = await PlanAsync(db, tenant.PlanCode, ct);
        tenant.RemoveExtra(plan, feature);
        db.Journal.Add(JournalEntry.Write(
            clock.GetUtcNow(), http.Actor(), id, "tenant.feature", $"Функция «{FeatureCatalog.Find(feature)?.Name ?? feature}» снова по тарифу"));
        return await ChangedAsync(tenant, db, ct);
    }

    /// <summary>
    /// T3, «Квоты»: adds to a limit of the plan for this company (more storage, more users), bought for a monthly price or
    /// given by exception with a reason. A bought addition costs the rest of a month already invoiced.
    /// </summary>
    [WolverinePut("/api/tenants/{id}/quotas/{resource}")]
    [Authorize(Policy = PlatformPolicies.Subscriptions)]
    public static async Task<(Ok<TenantRowDto>, OutgoingMessages)> SetQuotaExtra(
        string id, string resource, QuotaExtraRequest request, PlatformDbContext db, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        var tenant = await TenantAsync(db, id, ct);
        var plan = await PlanAsync(db, tenant.PlanCode, ct);
        var now = clock.GetUtcNow();
        var oldMonthly = tenant.MonthlyAmount(plan);
        tenant.SetQuotaExtra(plan, resource, request.Amount, request.MonthlyPrice, request.Reason, now, http.Actor());
        var what = $"Добавка «{QuotaNames.Name(resource)}» +{QuotaNames.Amount(resource, request.Amount)}";
        await SurchargeAsync(db, tenant, what, oldMonthly, tenant.MonthlyAmount(plan), now, http.Actor(), clock, ct);
        db.Journal.Add(JournalEntry.Write(
            now, http.Actor(), id, "tenant.quota",
            request.MonthlyPrice is > 0 ? $"{what} за {request.MonthlyPrice:0.00} BYN/мес" : $"{what} исключением: {request.Reason}"));
        return await ChangedAsync(tenant, db, ct);
    }

    [WolverineDelete("/api/tenants/{id}/quotas/{resource}")]
    [Authorize(Policy = PlatformPolicies.Subscriptions)]
    public static async Task<(Ok<TenantRowDto>, OutgoingMessages)> RemoveQuotaExtra(
        string id, string resource, PlatformDbContext db, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        var tenant = await TenantAsync(db, id, ct);
        var plan = await PlanAsync(db, tenant.PlanCode, ct);
        tenant.RemoveQuotaExtra(plan, resource);
        db.Journal.Add(JournalEntry.Write(clock.GetUtcNow(), http.Actor(), id, "tenant.quota", $"Лимит «{QuotaNames.Name(resource)}» снова по тарифу"));
        return await ChangedAsync(tenant, db, ct);
    }

    /// <summary>
    /// Deletes a closed company's data now, before its keeping ends (docs/platform.md, «Удаление компании»): the files, the
    /// rights, the index, the databases and the accounts. It cannot be undone, so the company's code is typed again.
    /// </summary>
    [WolverinePost("/api/tenants/{id}/deletion")]
    [Authorize(Policy = PlatformPolicies.DeleteTenants)]
    public static async Task<(Accepted, OutgoingMessages)> Delete(
        string id, DeleteTenantRequest request, PlatformDbContext db, HttpContext http, CancellationToken ct)
    {
        var tenant = await TenantAsync(db, id, ct);
        if (request.Confirm.Trim() != tenant.Id)
        {
            throw new DomainException($"Для удаления введите код арендатора {tenant.Id}.");
        }

        await EnsureDeletableAsync(db, tenant, ct);
        return (TypedResults.Accepted($"/api/tenants/{id}"), [new StartTenantDeletion(id, http.Actor(), "удалено вручную до конца срока хранения")]);
    }

    /// <summary>The retry button of a failed step of the deletion.</summary>
    [WolverinePost("/api/tenants/{id}/deletion/retry")]
    [Authorize(Policy = PlatformPolicies.DeleteTenants)]
    public static async Task<(Accepted, OutgoingMessages)> RetryDeletion(string id, PlatformDbContext db, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        var deletion = await db.Deletions.AsNoTracking().SingleOrDefaultAsync(d => d.Id == id, ct)
            ?? throw new NotFoundException($"Данные арендатора {id} не удаляются.");
        if (deletion.Error is null)
        {
            throw new ConflictException(deletion.Step == DeletionStep.Done ? "Данные арендатора уже удалены." : "Шаг удаления ещё выполняется.");
        }

        db.Journal.Add(JournalEntry.Write(clock.GetUtcNow(), http.Actor(), id, "tenant.deletion.retry", $"Повторить шаг удаления «{TenantDeletion.Title(deletion.Step)}»"));
        return (TypedResults.Accepted($"/api/tenants/{id}"), [new RetryTenantDeletion(id)]);
    }

    /// <summary>A company's data is deleted only when it is closed and nothing moves, restores or deletes it already.</summary>
    private static async Task EnsureDeletableAsync(PlatformDbContext db, Tenant tenant, CancellationToken ct)
    {
        if (await DeletionBlockerAsync(db, tenant, ct) is { } blocker)
        {
            throw new DomainException(blocker);
        }
    }

    private static async Task<string?> DeletionBlockerAsync(PlatformDbContext db, Tenant tenant, CancellationToken ct)
    {
        if (tenant.Status != TenantStatus.Disabled)
        {
            return $"Удалить можно только отключённого арендатора, а он в статусе {TenantLifecycle.Title(tenant.Status)}.";
        }

        if (await db.Deletions.AnyAsync(d => d.Id == tenant.Id, ct))
        {
            return "Данные арендатора уже удаляются.";
        }

        if (await db.Moves.AnyAsync(m => m.TenantId == tenant.Id && m.Step != MoveStep.Done && m.Step != MoveStep.Cancelled, ct)
            || await db.Restores.AnyAsync(r => r.TenantId == tenant.Id && r.Step != RestoreStep.Done && r.Step != RestoreStep.Cancelled, ct))
        {
            return "Базу арендатора сейчас переносят или восстанавливают: дождитесь конца.";
        }

        return null;
    }

    /// <summary>The retry button of a failed step of the preparation.</summary>
    [WolverinePost("/api/tenants/{id}/provisioning/retry")]
    [Authorize(Policy = PlatformPolicies.Provisioning)]
    public static async Task<(Accepted, OutgoingMessages)> RetryProvisioning(
        string id, PlatformDbContext db, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        var provisioning = await db.Provisionings.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, ct)
            ?? throw new NotFoundException($"Арендатор {id} не готовится.");
        if (provisioning.Step == ProvisioningStep.Done)
        {
            throw new DomainException("Арендатор уже подготовлен.");
        }

        if (provisioning.Error is null && provisioning.Step != ProvisioningStep.LeaseCore)
        {
            throw new ConflictException("Шаг подготовки ещё выполняется.");
        }

        db.Journal.Add(JournalEntry.Write(clock.GetUtcNow(), http.Actor(), id, "tenant.provisioning.retry", $"Повторить шаг «{TenantProvisioning.Title(provisioning.Step)}»"));
        return (TypedResults.Accepted($"/api/tenants/{id}"), [new RetryTenantProvisioning(id)]);
    }

    /// <summary>
    /// W1, W8: a dearer plan or a bought function costs the rest of a month already invoiced; the surcharge waits for the
    /// next invoice.
    /// </summary>
    private static async Task SurchargeAsync(
        PlatformDbContext db, Tenant tenant, string what, decimal oldMonthly, decimal newMonthly, DateTimeOffset now, string actor, TimeProvider clock, CancellationToken ct)
    {
        var today = SubscriptionEndpoints.Today(clock);
        var amount = Billing.Surcharge(oldMonthly, newMonthly, today);
        if (amount <= 0 || !await SubscriptionEndpoints.BilledAsync(db, tenant, today, ct))
        {
            return;
        }

        var charge = Charge.Create(tenant.Id, ChargeKind.Proration, $"{what}: доплата за {today:dd.MM}–{Billing.EndOfMonth(today):dd.MM.yyyy}", amount, now, actor);
        db.Charges.Add(charge);
        db.Journal.Add(JournalEntry.Write(now, actor, tenant.Id, "subscription.charge", $"{charge.Text}, {charge.Amount:0.00} BYN в следующий счёт"));
    }

    private static async Task<(Ok<TenantRowDto>, OutgoingMessages)> ChangedAsync(Tenant tenant, PlatformDbContext db, CancellationToken ct)
    {
        var plan = await PlanAsync(db, tenant.PlanCode, ct);
        var provisioning = await db.Provisionings.AsNoTracking().SingleOrDefaultAsync(p => p.Id == tenant.Id, ct);

        // LeaseCore takes the record as it is: every process of it, at once.
        return (TypedResults.Ok(TenantRowDto.From(tenant, plan, provisioning)), [new TenantChanged(tenant.ToRecord())]);
    }

    internal static async Task<Tenant> TenantAsync(PlatformDbContext db, string id, CancellationToken ct) =>
        await db.Tenants.SingleOrDefaultAsync(t => t.Id == id && t.Status != TenantStatus.Deleted, ct)
        ?? throw new NotFoundException($"Арендатора {id} нет.");

    /// <summary>The shared cluster a new company's database goes to (<see cref="ClusterPlacement"/>).</summary>
    private static async Task<Cluster> PlaceAsync(PlatformDbContext db, CancellationToken ct)
    {
        var clusters = await db.Clusters.AsNoTracking().ToListAsync(ct);
        var counts = await db.Tenants.Where(t => t.Status != TenantStatus.Deleted).GroupBy(t => t.Cluster)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        return ClusterPlacement.Choose(clusters, counts)
            ?? throw new DomainException("Нет общего кластера с местом для новой компании: добавьте кластер или поднимите лимит баз.");
    }

    internal static async Task<Plan> PlanAsync(PlatformDbContext db, string code, CancellationToken ct) =>
        await db.Plans.SingleOrDefaultAsync(p => p.Code == code, ct)
        ?? throw new NotFoundException($"Тарифа {code} нет.");

    private static async Task<TenantCardDto> CardAsync(
        Tenant tenant, PlatformDbContext db, IConfiguration configuration, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        var deletion = await db.Deletions.AsNoTracking().SingleOrDefaultAsync(d => d.Id == tenant.Id, ct);
        var canDelete = PlatformPolicies.Roles[PlatformPolicies.DeleteTenants].Any(http.User.IsInRole) && await DeletionBlockerAsync(db, tenant, ct) is null;
        var plan = await db.Plans.AsNoTracking().SingleAsync(p => p.Code == tenant.PlanCode, ct);
        var onPlan = await db.Tenants.CountAsync(t => t.PlanCode == plan.Code && t.Status != TenantStatus.Deleted, ct);
        var month = Billing.MonthOf(SubscriptionEndpoints.Today(clock));
        var usage = await db.Usage.AsNoTracking().SingleOrDefaultAsync(u => u.TenantId == tenant.Id && u.Month == month, ct);
        var provisioning = await db.Provisionings.AsNoTracking().SingleOrDefaultAsync(p => p.Id == tenant.Id, ct);
        var cluster = await db.Clusters.AsNoTracking().SingleAsync(c => c.Id == tenant.Cluster, ct);
        var move = await db.Moves.AsNoTracking().Where(m => m.TenantId == tenant.Id).OrderByDescending(m => m.StartedAt).FirstOrDefaultAsync(ct);
        var restore = await db.Restores.AsNoTracking().Where(r => r.TenantId == tenant.Id).OrderByDescending(r => r.StartedAt).FirstOrDefaultAsync(ct);
        var journal = await db.Journal.AsNoTracking().Where(j => j.TenantId == tenant.Id).OrderByDescending(j => j.At).ThenByDescending(j => j.Id).Take(50).ToListAsync(ct);
        var extras = tenant.Extras.ToDictionary(e => e.Feature);
        var features = FeatureCatalog.All.Select(f =>
        {
            var offer = plan.Offer(f.Code);
            var extra = extras.GetValueOrDefault(f.Code);
            var source = extra?.Kind switch
            {
                ExtraKind.AddOn => "addon",
                ExtraKind.Grant => "grant",
                ExtraKind.Revoke => "revoke",
                _ => offer.Availability == Availability.Included ? "plan" : "none",
            };
            return new TenantFeatureDto(f.Code, f.Name, tenant.Features.Contains(f.Code), source, offer.Availability, extra?.MonthlyPrice, extra?.Reason);
        }).ToList();
        var domain = configuration["Platform:TenantDomain"] ?? "leasecore.by";
        return new TenantCardDto(
            tenant.Id, tenant.Name, tenant.Status, tenant.Reason, tenant.StatusSince, tenant.DataKeptUntil, tenant.TrialEndsOn,
            PlanDto.From(plan, onPlan), tenant.MonthlyAmount(plan), features, $"{tenant.Id}.{domain}", tenant.Cluster, tenant.Database, tenant.Bucket,
            tenant.AdminEmail.Length == 0 ? null : new AdministratorDto(tenant.AdminEmail, tenant.AdminLastName, tenant.AdminFirstName, tenant.AdminMiddleName, tenant.AdminPersonnelNumber),
            tenant.CreatedAt, tenant.CreatedBy, TenantLifecycle.ManualFrom(tenant.Status), [.. tenant.History.Reverse()],
            provisioning is null ? null : ProvisioningDto.From(provisioning), [.. journal.Select(JournalEntryDto.From)],
            [.. Billing.Use(plan, tenant.QuotaExtras, usage).Select(QuotaUseDto.From)], usage?.MeasuredAt,
            tenant.Status is TenantStatus.Grace or TenantStatus.Suspended or TenantStatus.Disabled ? tenant.Hold : null,
            cluster.Name, cluster.Tier, tenant.Maintenance, move is null ? null : MoveDto.From(move), restore is null ? null : RestoreDto.From(restore),
            [.. tenant.QuotaExtras.Select(QuotaExtraDto.From)], deletion is null ? null : DeletionDto.From(deletion), canDelete);
    }
}
