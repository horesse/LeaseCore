using LeaseCore.Platform.Contracts;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Platform.Api.Domain;

/// <summary>Where a company is in its life with LeaseCore (docs/platform.md); LeaseCore knows all but <see cref="Deleted"/>.</summary>
public enum TenantStatus
{
    Provisioning,
    Trial,
    Active,
    Grace,
    Suspended,
    Disabled,
    Deleted,
}

/// <summary>How a company got a function besides its plan.</summary>
public enum ExtraKind
{
    /// <summary>Bought on top of the plan, for the plan's add-on price.</summary>
    AddOn,

    /// <summary>An exception of the platform: given without the plan (a pilot, a promise of sales).</summary>
    Grant,

    /// <summary>An exception of the platform: taken away although the plan has it.</summary>
    Revoke,
}

/// <summary>A function a company has or lacks besides its plan.</summary>
public sealed record TenantExtra(string Feature, ExtraKind Kind, decimal? MonthlyPrice, string? Reason, DateTimeOffset Since, string By);

/// <summary>
/// An addition to a limit of the plan for one company: <paramref name="Amount"/> of <paramref name="Resource"/> (bytes for
/// storage and the database) on top of the plan's, for <paramref name="MonthlyPrice"/> a month or, without one, as an
/// exception with <paramref name="Reason"/>.
/// </summary>
public sealed record QuotaExtra(string Resource, long Amount, decimal? MonthlyPrice, string? Reason, DateTimeOffset Since, string By);

/// <summary>A change of a company's status: who, when and why.</summary>
public sealed record TenantStatusChange(TenantStatus From, TenantStatus To, string? Reason, DateTimeOffset At, string By);

/// <summary>
/// A leasing company of the platform's catalog (docs/platform.md): its plan, the functions it bought or got by exception,
/// its status and where its data lives. The platform computes its functions (<see cref="Features"/>) and LeaseCore reads
/// them as they are.
/// </summary>
public sealed class Tenant
{
    /// <summary>How long a closed company's data is kept.</summary>
    public static readonly int DataKeptDays = 90;

    /// <summary>How long the trial lasts.</summary>
    public static readonly int TrialDays = 14;

    private readonly List<TenantExtra> _extras = [];
    private readonly List<QuotaExtra> _quotaExtras = [];
    private readonly List<TenantStatusChange> _history = [];

    private Tenant()
    {
    }

    /// <summary>The company's code: its host and Keycloak organization. Never changes.</summary>
    public string Id { get; private set; } = null!;

    public string Name { get; private set; } = null!;

    public TenantStatus Status { get; private set; }

    public string? Reason { get; private set; }

    public DateTimeOffset StatusSince { get; private set; }

    public DateOnly? DataKeptUntil { get; private set; }

    public DateOnly? TrialEndsOn { get; private set; }

    public string PlanCode { get; private set; } = null!;

    /// <summary>The plan's name, kept with the company for LeaseCore's record.</summary>
    public string PlanName { get; private set; } = null!;

    /// <summary>The limits of its plan, kept with the company: LeaseCore reads them in its record.</summary>
    public TenantQuota[] Quotas { get; private set; } = [];

    /// <summary>Who pays its invoices.</summary>
    public Payer? Payer { get; private set; }

    /// <summary>
    /// The first day it pays for (the end of the trial, the day it was seeded): its first invoice is for the rest of that
    /// month. <see langword="null"/> during the trial.
    /// </summary>
    public DateOnly? PayingSince { get; private set; }

    /// <summary>
    /// The overdue invoice that put it into the grace period or suspended it; the payment of it lets it work again. Kept
    /// when an administrator lets it work before the payment, so the billing does not hold it again for the same invoice.
    /// </summary>
    public UnpaidInvoice? Hold { get; private set; }

    /// <summary>The functions it has now: the plan's, the bought ones and the exceptions.</summary>
    public string[] Features { get; private set; } = [];

    public string Cluster { get; private set; } = null!;

    public string Database { get; private set; } = null!;

    public string Bucket { get; private set; } = null!;

    /// <summary>
    /// Its own PostgreSQL role, the owner of its database (docs/multitenancy.md, «Роль на компанию»); the password is in
    /// OpenBao. <see langword="null"/> until the platform gives it one: LeaseCore logs in with the cluster's credentials.
    /// </summary>
    public string? Role { get; private set; }

    /// <summary>The platform works on its database (a move): LeaseCore keeps it read-only and shows the words to its staff.</summary>
    public string? Maintenance { get; private set; }

    /// <summary>A company of development: LeaseCore puts its demo data into it.</summary>
    public bool Demo { get; private set; }

    public string AdminEmail { get; private set; } = null!;

    public string AdminLastName { get; private set; } = null!;

    public string AdminFirstName { get; private set; } = null!;

    public string? AdminMiddleName { get; private set; }

    public string? AdminPersonnelNumber { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public string CreatedBy { get; private set; } = null!;

    public IReadOnlyList<TenantExtra> Extras => _extras;

    /// <summary>Limits added to the plan's for this company (T3, «Квоты»): more storage, more users.</summary>
    public IReadOnlyList<QuotaExtra> QuotaExtras => _quotaExtras;

    public IReadOnlyList<TenantStatusChange> History => _history;

    /// <summary>A new company on <paramref name="cluster"/>, being prepared: a database <c>leasecore_&lt;code&gt;</c> and a bucket <c>lc-&lt;code&gt;</c>.</summary>
    public static Tenant Register(string id, string name, Plan plan, TenantAdministrator admin, DateTimeOffset at, string by, string cluster = SharedCluster)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(admin);
        var tenant = new Tenant
        {
            Id = id,
            Name = name.Trim(),
            Status = TenantStatus.Provisioning,
            StatusSince = at,
            PlanCode = plan.Code,
            PlanName = plan.Name,
            Cluster = cluster,
            Database = DatabaseOf(id),
            Bucket = $"lc-{id}",
            AdminEmail = admin.Email.Trim(),
            AdminLastName = admin.LastName.Trim(),
            AdminFirstName = admin.FirstName.Trim(),
            AdminMiddleName = string.IsNullOrWhiteSpace(admin.MiddleName) ? null : admin.MiddleName.Trim(),
            AdminPersonnelNumber = string.IsNullOrWhiteSpace(admin.PersonnelNumber) ? null : admin.PersonnelNumber.Trim(),
            CreatedAt = at,
            CreatedBy = by,
        };
        tenant._history.Add(new TenantStatusChange(TenantStatus.Provisioning, TenantStatus.Provisioning, "Создан", at, by));
        tenant.Recompute(plan);
        return tenant;
    }

    /// <summary>A company that works already (the demo companies of development): it is not prepared again.</summary>
    public static Tenant Existing(string id, string name, Plan plan, string database, string? bucket, bool demo, DateTimeOffset at) => new()
    {
        Id = id,
        Name = name,
        Status = TenantStatus.Active,
        StatusSince = at,
        PlanCode = plan.Code,
        Cluster = SharedCluster,
        Database = database,
        Bucket = bucket ?? $"lc-{id}",
        Demo = demo,
        AdminEmail = string.Empty,
        AdminLastName = string.Empty,
        AdminFirstName = string.Empty,
        CreatedAt = at,
        CreatedBy = "seed",
        Features = Effective(plan, []),
        PlanName = plan.Name,
        Quotas = QuotasOf(plan, []),
        PayingSince = Billing.MonthOf(DateOnly.FromDateTime(at.UtcDateTime)),
    };

    /// <summary>The cluster of the companies seeded from the configuration and of a catalog from before the registry.</summary>
    public const string SharedCluster = "shared";

    public static string DatabaseOf(string id) => $"leasecore_{id.Replace('-', '_')}";

    /// <summary>The company is prepared: the trial starts with the plan's functions.</summary>
    public void Prepared(Plan plan, DateTimeOffset at, DateOnly today)
    {
        Move(TenantStatus.Trial, null, at, "platform");
        TrialEndsOn = today.AddDays(TrialDays);
        Recompute(plan);
    }

    /// <summary>The trial is over on <paramref name="today"/>: the company pays from today (the billing's daily run).</summary>
    public bool TrialEnds(DateOnly today, DateTimeOffset at)
    {
        if (Status != TenantStatus.Trial || TrialEndsOn is not { } end || end > today)
        {
            return false;
        }

        Move(TenantStatus.Active, null, at, "billing", today);
        return true;
    }

    /// <summary>
    /// The billing holds the company for an overdue invoice: the grace period first, then suspension. Nothing happens
    /// when it is held for this invoice already in this status, or an administrator let it work in spite of it.
    /// </summary>
    public bool HoldFor(UnpaidInvoice invoice, TenantStatus to, string? reason, DateTimeOffset at, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        if (to is not (TenantStatus.Grace or TenantStatus.Suspended))
        {
            throw new ArgumentOutOfRangeException(nameof(to), to, "The billing moves a company only to the grace period or suspends it.");
        }

        var expected = to == TenantStatus.Grace ? TenantStatus.Active : TenantStatus.Grace;
        if (Status != expected || (to == TenantStatus.Grace && Hold?.Number == invoice.Number))
        {
            return false;
        }

        Move(to, reason, at, "billing", today);
        Hold = invoice;
        return true;
    }

    /// <summary>
    /// The invoice that held the company is paid: it works again when the billing had stopped it, and it is held by the
    /// next overdue invoice when there is one.
    /// </summary>
    public bool Paid(string number, UnpaidInvoice? nextOverdue, DateTimeOffset at, string by)
    {
        if (Hold?.Number != number)
        {
            return false;
        }

        Hold = nextOverdue;
        if (nextOverdue is null && Status is TenantStatus.Grace or TenantStatus.Suspended or TenantStatus.Disabled)
        {
            Move(TenantStatus.Active, null, at, by);
        }

        return true;
    }

    /// <summary>Who pays the company's invoices.</summary>
    public void SetPayer(Payer payer)
    {
        ArgumentNullException.ThrowIfNull(payer);
        ArgumentException.ThrowIfNullOrWhiteSpace(payer.Name);
        Payer = payer;
    }

    /// <summary>The platform moves the company (<see cref="TenantLifecycle"/>); closing it keeps its data for <see cref="DataKeptDays"/>.</summary>
    public void Move(TenantStatus to, string? reason, DateTimeOffset at, string by, DateOnly? today = null)
    {
        if (!TenantLifecycle.Allows(Status, to))
        {
            throw new DomainException($"Арендатора в статусе {TenantLifecycle.Title(Status)} нельзя перевести в {TenantLifecycle.Title(to)}.");
        }

        if (TenantLifecycle.NeedsReason(to) && string.IsNullOrWhiteSpace(reason))
        {
            throw new DomainException($"Для статуса {TenantLifecycle.Title(to)} нужна причина: её увидят сотрудники компании.");
        }

        _history.Add(new TenantStatusChange(Status, to, reason, at, by));
        if (Status == TenantStatus.Trial && to == TenantStatus.Active)
        {
            PayingSince = today ?? DateOnly.FromDateTime(at.UtcDateTime);
        }

        Status = to;
        Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        StatusSince = at;
        DataKeptUntil = to == TenantStatus.Disabled ? (today ?? DateOnly.FromDateTime(at.UtcDateTime)).AddDays(DataKeptDays) : null;
    }

    /// <summary>Its database is being moved: read only until <see cref="Relocate"/> or the move is cancelled.</summary>
    public void StartMaintenance(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        Maintenance = text;
    }

    public void EndMaintenance() => Maintenance = null;

    /// <summary>Its database is now <paramref name="database"/> on <paramref name="cluster"/>.</summary>
    /// <summary>The company's database belongs to its own role from now on.</summary>
    public void UseRole(string role)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(role);
        Role = role;
    }

    public void Relocate(string cluster, string database)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cluster);
        ArgumentException.ThrowIfNullOrWhiteSpace(database);
        Cluster = cluster;
        Database = database;
    }

    /// <summary>
    /// The company's data is deleted (docs/platform.md, «Удаление компании»): the record keeps its name, payer and history
    /// for the invoices and the journal, not the personal data of its first administrator.
    /// </summary>
    public void Forget()
    {
        if (Status != TenantStatus.Deleted)
        {
            throw new DomainException("Данные администратора стираются только у удалённой компании.");
        }

        AdminEmail = string.Empty;
        AdminLastName = string.Empty;
        AdminFirstName = string.Empty;
        AdminMiddleName = null;
        AdminPersonnelNumber = null;
    }

    public void Rename(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
    }

    /// <summary>
    /// A new plan: bought functions the new plan includes are not paid for any more, and the ones it does not offer to buy
    /// end with the old plan. Exceptions stay.
    /// </summary>
    public void ChangePlan(Plan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (Status is TenantStatus.Provisioning or TenantStatus.Disabled or TenantStatus.Deleted)
        {
            throw new DomainException($"Тариф арендатора в статусе {TenantLifecycle.Title(Status)} не меняется.");
        }

        if (plan.Trial && PlanCode != plan.Code)
        {
            throw new DomainException("Пробный тариф выбирается только при создании арендатора.");
        }

        PlanCode = plan.Code;
        _extras.RemoveAll(e => e.Kind == ExtraKind.AddOn && plan.Offer(e.Feature).Availability != Availability.AddOn);
        // An addition to a limit the new plan does not have would add to nothing.
        _quotaExtras.RemoveAll(e => plan.Quota(e.Resource) is null);
        Recompute(plan);
    }

    /// <summary>
    /// Adds <paramref name="amount"/> to the plan's limit of <paramref name="resource"/> (bytes for storage and the database)
    /// for <paramref name="monthlyPrice"/> a month; without a price it is an exception of the platform and needs a reason.
    /// Replaces the company's previous addition to that limit.
    /// </summary>
    public void SetQuotaExtra(Plan plan, string resource, long amount, decimal? monthlyPrice, string? reason, DateTimeOffset at, string by)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!QuotaResources.All.Contains(resource))
        {
            throw new DomainException($"Квоты {resource} нет.");
        }

        if (plan.Quota(resource) is null)
        {
            throw new DomainException($"У тарифа {plan.Name} нет лимита «{QuotaNames.Name(resource)}»: добавлять не к чему.");
        }

        if (amount <= 0)
        {
            throw new DomainException("Добавка к лимиту должна быть больше нуля.");
        }

        if (monthlyPrice is < 0)
        {
            throw new DomainException("Цена добавки не может быть отрицательной.");
        }

        if (monthlyPrice is not > 0 && string.IsNullOrWhiteSpace(reason))
        {
            throw new DomainException("Бесплатная добавка к лимиту это исключение из тарифа: нужна причина.");
        }

        _quotaExtras.RemoveAll(e => e.Resource == resource);
        _quotaExtras.Add(new QuotaExtra(
            resource, amount, monthlyPrice is > 0 ? monthlyPrice : null, string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(), at, by));
        Recompute(plan);
    }

    /// <summary>The limit goes back to the plan's.</summary>
    public void RemoveQuotaExtra(Plan plan, string resource)
    {
        if (_quotaExtras.RemoveAll(e => e.Resource == resource) == 0)
        {
            throw new NotFoundException($"У арендатора нет добавки к лимиту {resource}.");
        }

        Recompute(plan);
    }

    /// <summary>A function bought on top of the plan, or given or taken away by exception.</summary>
    public void AddExtra(Plan plan, string feature, ExtraKind kind, string? reason, DateTimeOffset at, string by)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!SharedKernel.Tenancy.Features.All.Contains(feature))
        {
            throw new DomainException($"Функции {feature} нет.");
        }

        var offer = plan.Offer(feature);
        var price = kind switch
        {
            ExtraKind.AddOn when offer.Availability == Availability.AddOn => offer.AddOnPrice,
            ExtraKind.AddOn => throw new DomainException($"Тариф {plan.Name} не предлагает докупить функцию {feature}."),
            ExtraKind.Grant when offer.Availability == Availability.Included => throw new DomainException($"Функция {feature} уже входит в тариф {plan.Name}."),
            ExtraKind.Revoke when offer.Availability != Availability.Included && !_extras.Any(e => e.Feature == feature && e.Kind == ExtraKind.AddOn) =>
                throw new DomainException($"У арендатора нет функции {feature}: отключать нечего."),
            _ => (decimal?)null,
        };
        if (kind != ExtraKind.AddOn && string.IsNullOrWhiteSpace(reason))
        {
            throw new DomainException("Для исключения из тарифа нужна причина.");
        }

        _extras.RemoveAll(e => e.Feature == feature);
        _extras.Add(new TenantExtra(feature, kind, price, string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(), at, by));
        Recompute(plan);
    }

    /// <summary>The function goes back to what the plan says.</summary>
    public void RemoveExtra(Plan plan, string feature)
    {
        if (_extras.RemoveAll(e => e.Feature == feature) == 0)
        {
            throw new NotFoundException($"У арендатора нет докупленной функции или исключения {feature}.");
        }

        Recompute(plan);
    }

    /// <summary>The plan changed its offer: the company's functions follow.</summary>
    public void Recompute(Plan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        Features = Effective(plan, _extras);
        PlanName = plan.Name;
        Quotas = QuotasOf(plan, _quotaExtras);
    }

    private static TenantQuota[] QuotasOf(Plan plan, IEnumerable<QuotaExtra> extras) =>
        [.. Billing.Quotas(plan, extras).Select(q => new TenantQuota(q.Resource, q.Limit, q.Kind))];

    /// <summary>The functions of a plan with the extras of a company, in the order of <see cref="SharedKernel.Tenancy.Features.All"/>.</summary>
    public static string[] Effective(Plan plan, IEnumerable<TenantExtra> extras)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var byFeature = extras.ToDictionary(e => e.Feature, e => e.Kind, StringComparer.Ordinal);
        return
        [
            .. SharedKernel.Tenancy.Features.All.Where(f => byFeature.TryGetValue(f, out var kind)
                ? kind != ExtraKind.Revoke
                : plan.Offer(f).Availability == Availability.Included),
        ];
    }

    /// <summary>
    /// What the company pays a month: the plan, the bought functions and the bought additions to its limits; nothing
    /// during the trial or when closed.
    /// </summary>
    public decimal MonthlyAmount(Plan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return Status is TenantStatus.Active or TenantStatus.Grace or TenantStatus.Suspended
            ? plan.MonthlyPrice + _extras.Where(e => e.Kind == ExtraKind.AddOn).Sum(e => e.MonthlyPrice ?? 0) + _quotaExtras.Sum(e => e.MonthlyPrice ?? 0)
            : 0;
    }

    /// <summary>The record LeaseCore reads.</summary>
    public TenantRecord ToRecord() => new(
        Id, Name, Status.ToString(), Reason, StatusSince, DataKeptUntil, Features, Cluster, Database, Bucket, Demo, PlanName, Quotas,
        Status is TenantStatus.Grace or TenantStatus.Suspended or TenantStatus.Disabled ? Hold : null, Maintenance, Role);

    public TenantAdministrator Administrator() => new(AdminEmail, AdminLastName, AdminFirstName, AdminMiddleName, AdminPersonnelNumber);
}

/// <summary>Which status follows which (docs/platform.md, «Статусы»): a pure function, the endpoints and the saga ask it.</summary>
public static class TenantLifecycle
{
    private static readonly Dictionary<TenantStatus, TenantStatus[]> Next = new()
    {
        [TenantStatus.Provisioning] = [TenantStatus.Trial, TenantStatus.Disabled],
        [TenantStatus.Trial] = [TenantStatus.Active, TenantStatus.Grace, TenantStatus.Suspended, TenantStatus.Disabled],
        [TenantStatus.Active] = [TenantStatus.Grace, TenantStatus.Suspended, TenantStatus.Disabled],
        [TenantStatus.Grace] = [TenantStatus.Active, TenantStatus.Suspended, TenantStatus.Disabled],
        [TenantStatus.Suspended] = [TenantStatus.Active, TenantStatus.Disabled],
        [TenantStatus.Disabled] = [TenantStatus.Active, TenantStatus.Deleted],
        [TenantStatus.Deleted] = [],
    };

    public static bool Allows(TenantStatus from, TenantStatus to) => Next[from].Contains(to);

    /// <summary>The statuses the platform's administrator may move a company to from <paramref name="from"/>: preparation ends only by the saga, deletion only by the operations of the platform.</summary>
    public static IReadOnlyList<TenantStatus> ManualFrom(TenantStatus from) =>
        [.. Next[from].Where(s => s is not TenantStatus.Trial and not TenantStatus.Deleted)];

    /// <summary>The staff of a suspended or closed company read the reason on their screen.</summary>
    public static bool NeedsReason(TenantStatus to) => to is TenantStatus.Suspended or TenantStatus.Disabled;

    public static string Title(TenantStatus status) => status switch
    {
        TenantStatus.Provisioning => "«Подготовка»",
        TenantStatus.Trial => "«Пробный»",
        TenantStatus.Active => "«Активен»",
        TenantStatus.Grace => "«Льготный период»",
        TenantStatus.Suspended => "«Приостановлен»",
        TenantStatus.Disabled => "«Отключён»",
        _ => "«Удалён»",
    };
}
