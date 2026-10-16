using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.Platform.Contracts;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Api.Endpoints;

/// <summary>The company of the address, as the web app sees it before the sign-in.</summary>
/// <param name="Id">The company's code: the first label of the host.</param>
/// <param name="Name">The company's name for the screens.</param>
/// <param name="Status">Where the company is: the web app picks its screen by it (X1, X3, X5).</param>
/// <param name="ReadOnly">Reads work, writes answer 423 (<see cref="TenantStatus.Suspended"/>, or <paramref name="Maintenance"/>).</param>
/// <param name="Reason">Why the company is suspended or closed, for its staff.</param>
/// <param name="Since">When the status began.</param>
/// <param name="DataKeptUntil">A closed company's data is kept until this day.</param>
/// <param name="Features">The paid functions of the company's plan.</param>
/// <param name="Maintenance">The platform works on the company's database: read only for its duration; the words for the banner.</param>
public sealed record TenantInfo(
    string Id,
    string Name,
    TenantStatus Status,
    bool ReadOnly,
    string? Reason,
    DateTimeOffset? Since,
    DateOnly? DataKeptUntil,
    IReadOnlyList<string> Features,
    string? Maintenance = null);

/// <summary>A limit of the company's plan and how much of it is used now.</summary>
/// <param name="Resource">One of the platform's quota resources (<c>users</c>, <c>storage</c>…).</param>
/// <param name="Name">The resource in words.</param>
/// <param name="Limit">The limit, in bytes for storage and the database.</param>
/// <param name="Kind"><c>hard</c>, <c>soft</c> (10% more), <c>overage</c> (billed over the limit) or <c>rate</c>.</param>
/// <param name="Used">Used now; <see langword="null"/> when LeaseCore does not measure it yet.</param>
/// <param name="Percent">Used of the limit.</param>
public sealed record TenantQuotaUse(string Resource, string Name, long Limit, string Kind, long? Used, int? Percent);

/// <summary>«Тариф и лимиты» of the company's administrators, and X2 of its owner when the company is stopped.</summary>
/// <param name="Plan">The plan's name.</param>
/// <param name="Status">Where the company is.</param>
/// <param name="Quotas">The plan's limits and their use now.</param>
/// <param name="UnpaidInvoice">The overdue invoice that holds the company in the grace period, suspended or closed.</param>
/// <param name="MeasuredAt">When the use was measured.</param>
public sealed record TenantSubscription(string? Plan, TenantStatus Status, IReadOnlyList<TenantQuotaUse> Quotas, UnpaidInvoice? UnpaidInvoice, DateTimeOffset MeasuredAt);

/// <summary>
/// The company of the request's host, its status and plan. Anonymous and answered in every status: the web app reads it
/// before the sign-in to show «Такого адреса нет», «Готовим ваш LeaseCore» or «Доступ закрыт» instead of the login form.
/// A host of no company answers 404 <c>TENANT_NOT_FOUND</c> before this endpoint (<see cref="TenancySetup.UseTenancy"/>).
/// </summary>
[Tags("Account")]
public static class TenantEndpoints
{
    [NonTransactional]
    [AllowAnonymous]
    [WolverineGet(TenancySetup.TenantInfoPath, OperationId = "GetTenant")]
    public static Ok<TenantInfo> GetTenant(CurrentTenant current)
    {
        ArgumentNullException.ThrowIfNull(current);
        var tenant = current.Required;
        var state = current.State!;
        return TypedResults.Ok(new TenantInfo(
            tenant.Id, tenant.Name, state.Status, state.ReadOnly, state.Reason, state.Since, state.DataKeptUntil, state.EnabledFeatures, state.Maintenance));
    }

    /// <summary>
    /// The plan's limits and their use, measured now, and the overdue invoice. Under <see cref="TenancySetup.TenantInfoPath"/>
    /// it answers in every status: the owner of a closed company sees the invoice to pay (X2).
    /// </summary>
    [NonTransactional]
    [Authorize(Policy = Policies.ReferenceAdmin)]
    [WolverineGet(TenancySetup.TenantInfoPath + "/subscription", OperationId = "GetSubscription")]
    public static async Task<Ok<TenantSubscription>> GetSubscription(CurrentTenant current, TenantUsage usage, TimeProvider clock, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(usage);
        var state = current.State!;
        var measured = await usage.MeasureAsync(ct);
        var quotas = (state.Quotas ?? [])
            .Select(q => (Quota: q, Used: measured.TryGetValue(q.Resource, out var used) ? used : (long?)null))
            .Select(x => new TenantQuotaUse(
                x.Quota.Resource, QuotaWords.Name(x.Quota.Resource), x.Quota.Limit, x.Quota.Kind, x.Used,
                x.Used is { } u ? (int)Math.Min(999, x.Quota.Limit <= 0 ? (u > 0 ? 100 : 0) : u * 100 / x.Quota.Limit) : null))
            .ToList();
        return TypedResults.Ok(new TenantSubscription(state.Plan, state.Status, quotas, state.UnpaidInvoice, clock.GetUtcNow()));
    }
}
