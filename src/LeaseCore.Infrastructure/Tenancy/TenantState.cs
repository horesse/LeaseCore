using LeaseCore.Platform.Contracts;
using LeaseCore.SharedKernel.Tenancy;
using Microsoft.AspNetCore.Http;

namespace LeaseCore.Infrastructure.Tenancy;

/// <summary>Where a company is in its life with LeaseCore; the platform moves it (docs/multitenancy.md, «Статус компании»).</summary>
public enum TenantStatus
{
    /// <summary>The database, reference data and rights are being prepared: nothing works yet (503).</summary>
    Provisioning,

    /// <summary>The trial period: everything works.</summary>
    Trial,

    /// <summary>Paid and working.</summary>
    Active,

    /// <summary>An invoice is overdue, everything still works; the owner and the administrators see a reminder.</summary>
    Grace,

    /// <summary>Read only: reads work, writes answer 423, jobs and letters stop.</summary>
    Suspended,

    /// <summary>Closed: nothing works (403); the data is kept until <see cref="TenantState.DataKeptUntil"/>.</summary>
    Disabled,
}

/// <summary>A company's status and the paid functions of its plan.</summary>
/// <param name="Status">Where the company is.</param>
/// <param name="Reason">Why it is suspended or closed, in words for its staff («Счёт за сентябрь не оплачен»).</param>
/// <param name="Since">When the status began.</param>
/// <param name="DataKeptUntil">A closed company's data is kept until this day, then removed.</param>
/// <param name="Features">The paid functions of the plan (<see cref="Features"/>); <see langword="null"/> is all of them.</param>
/// <param name="Plan">The name of the plan, for the administrators.</param>
/// <param name="Quotas">The limits of the plan (docs/platform.md, «Квоты»); <see langword="null"/> or a resource it does not name is no limit.</param>
/// <param name="UnpaidInvoice">The overdue invoice that holds the company in the grace period, suspended or closed.</param>
/// <param name="Maintenance">The platform works on the company's database (a move): read only, no jobs; the words are for its staff.</param>
public sealed record TenantState(
    TenantStatus Status,
    string? Reason = null,
    DateTimeOffset? Since = null,
    DateOnly? DataKeptUntil = null,
    IReadOnlySet<string>? Features = null,
    string? Plan = null,
    IReadOnlyList<TenantQuota>? Quotas = null,
    UnpaidInvoice? UnpaidInvoice = null,
    string? Maintenance = null)
{
    /// <summary>The plan's limit of <paramref name="resource"/> (<see cref="QuotaResources"/>), or <see langword="null"/>.</summary>
    public TenantQuota? Quota(string resource) => Quotas?.FirstOrDefault(q => q.Resource == resource);

    /// <summary>A working company with every function: the state of a company the configuration says nothing about.</summary>
    public static TenantState Working { get; } = new(TenantStatus.Active);

    /// <summary>Its staff works: reads, writes, jobs and letters.</summary>
    public bool Works => Status is (TenantStatus.Trial or TenantStatus.Active or TenantStatus.Grace) && Maintenance is null;

    /// <summary>Reads work, writes do not.</summary>
    public bool ReadOnly => Status == TenantStatus.Suspended || (Maintenance is not null && Status is not (TenantStatus.Provisioning or TenantStatus.Disabled));

    /// <summary>The plan includes <paramref name="feature"/>.</summary>
    public bool Has(string feature) => Features is null || Features.Contains(feature);

    /// <summary>The functions of the plan, all of them when the plan names none.</summary>
    public IReadOnlyList<string> EnabledFeatures => [.. SharedKernel.Tenancy.Features.All.Where(Has)];

    /// <summary>
    /// What a request to the API meets in this status (the table «статус → экран → код» of the design), or
    /// <see langword="null"/> when it goes on. A pure function of the status and the method.
    /// </summary>
    public TenantRefusal? Refuses(string method) => Status switch
    {
        TenantStatus.Provisioning => new(503, TenantProblems.Provisioning, "Компания ещё готовится", "База, справочники и права компании ещё создаются."),
        TenantStatus.Disabled => new(403, TenantProblems.Disabled, "Доступ к LeaseCore закрыт", Reason ?? "Работа компании в LeaseCore остановлена."),
        TenantStatus.Suspended when !IsRead(method) => new(423, TenantProblems.ReadOnly, "Изменения недоступны", "Работа компании приостановлена, доступен только просмотр."),
        _ when Maintenance is not null && !IsRead(method) => new(423, TenantProblems.Maintenance, "Идёт обслуживание", Maintenance),
        _ => null,
    };

    private static bool IsRead(string method) => HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method);
}

/// <summary>The answer a request gets instead of going on: a status, a code for the web app's screen and the words.</summary>
public sealed record TenantRefusal(int Status, string Code, string Title, string Detail);
