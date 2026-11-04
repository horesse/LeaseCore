using LeaseCore.Infrastructure.Authorization;
using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace LeaseCore.Infrastructure.Security;

public static class AuthorizationSetup
{
    /// <summary>
    /// Every named policy (<see cref="Policies"/>) is a relation of the company in OpenFGA (docs/authorization.md): the
    /// policy passes when <see cref="CallerAccessMiddleware"/> found it among the caller's relations. Only
    /// <see cref="Policies.Authenticated"/> asks nothing more than a valid token.
    /// </summary>
    public static IHostApplicationBuilder AddLeaseCoreAuthorization(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var authorization = builder.Services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(Policies.Authenticated, p => p.RequireAuthenticatedUser());
        foreach (var (policy, relation) in AccessModel.PolicyRelations)
        {
            authorization.AddPolicy(policy, p => p.RequireAuthenticatedUser().AddRequirements(new AccessRequirement(relation)));
        }

        builder.Services.AddSingleton<IAuthorizationHandler, AccessRequirementHandler>();
        builder.Services.AddSingleton<IAuthorizationMiddlewareResultHandler, SecurityLoggingResultHandler>();

        // OpenFGA: the client, the answers per caller, the tuples' reconciliation.
        builder.Services.AddSingleton(AccessSettings.From(builder.Configuration));
        builder.Services.AddHttpClient(AccessSettings.ConnectionName);
        builder.Services.AddHybridCache();
        builder.Services.AddMetrics();
        builder.Services.AddSingleton<AccessMetrics>();
        builder.Services.AddSingleton<AccessStore>();
        builder.Services.AddSingleton<ITenantResource, AccessStoreTenants>();
        builder.Services.AddSingleton<AccessResolver>();
        builder.Services.AddSingleton<AccessReconciler>();
        builder.Services.AddScoped<CallerAccess>();
        builder.Services.AddSingleton(SeparationOfDuties.From(builder.Configuration));
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IAccessTupleSource, RoleWiringSource>());
        builder.Services.AddHealthChecks().AddCheck<OpenFgaHealthCheck>("openfga");
        return builder;
    }
}

/// <summary>
/// Healthy when the store of every tenant is ready (the server answers and the model is written) and its answers of the
/// last minutes were quick and sound; ORG-23: degraded when one failed or the 95th percentile is slow (<see cref="AccessSettings.SlowCall"/>).
/// </summary>
internal sealed class OpenFgaHealthCheck(AccessStore store, CurrentTenant tenants, AccessMetrics metrics, AccessSettings settings) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            foreach (var tenant in tenants.All)
            {
                using (tenants.Use(tenant))
                {
                    await store.EnsureReadyAsync(cancellationToken);
                    await store.ReadAsync(null, null, AccessModel.Company, cancellationToken);
                }
            }

            var recent = metrics.Recent();
            var data = new Dictionary<string, object>
            {
                ["calls"] = recent.Calls,
                ["failures"] = recent.Failures,
                ["p95_ms"] = (long)recent.P95.TotalMilliseconds,
            };
            var window = (int)AccessMetrics.Window.TotalMinutes;
            return recent.Failures > 0
                ? HealthCheckResult.Degraded($"OpenFGA: {recent.Failures} of {recent.Calls} calls failed in {window} min.", data: data)
                : recent.P95 >= settings.SlowCall
                    ? HealthCheckResult.Degraded($"OpenFGA: p95 {recent.P95.TotalMilliseconds:0} ms in {window} min, slow from {settings.SlowCall.TotalMilliseconds:0} ms.", data: data)
                    : HealthCheckResult.Healthy(data: data);
        }
        catch (Exception e) when (e is HttpRequestException or OpenFga.Sdk.Exceptions.FgaApiError or TaskCanceledException)
        {
            return HealthCheckResult.Unhealthy(e.Message, e);
        }
    }
}
