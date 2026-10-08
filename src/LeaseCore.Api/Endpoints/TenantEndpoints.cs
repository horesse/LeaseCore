using LeaseCore.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Api.Endpoints;

/// <summary>The company of the address, as the web app sees it before the sign-in.</summary>
/// <param name="Id">The company's code: the first label of the host.</param>
/// <param name="Name">The company's name for the screens.</param>
/// <param name="Status">Where the company is: the web app picks its screen by it (X1, X3, X5).</param>
/// <param name="ReadOnly">Reads work, writes answer 423 (<see cref="TenantStatus.Suspended"/>).</param>
/// <param name="Reason">Why the company is suspended or closed, for its staff.</param>
/// <param name="Since">When the status began.</param>
/// <param name="DataKeptUntil">A closed company's data is kept until this day.</param>
/// <param name="Features">The paid functions of the company's plan.</param>
public sealed record TenantInfo(
    string Id,
    string Name,
    TenantStatus Status,
    bool ReadOnly,
    string? Reason,
    DateTimeOffset? Since,
    DateOnly? DataKeptUntil,
    IReadOnlyList<string> Features);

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
            tenant.Id, tenant.Name, state.Status, state.ReadOnly, state.Reason, state.Since, state.DataKeptUntil, state.EnabledFeatures));
    }
}
