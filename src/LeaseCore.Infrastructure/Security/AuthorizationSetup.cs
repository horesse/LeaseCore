using LeaseCore.Infrastructure.Authorization;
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
        builder.Services.AddSingleton<AccessStore>();
        builder.Services.AddSingleton<AccessResolver>();
        builder.Services.AddSingleton<AccessReconciler>();
        builder.Services.AddScoped<CallerAccess>();
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IAccessTupleSource, RoleWiringSource>());
        builder.Services.AddHealthChecks().AddCheck<OpenFgaHealthCheck>("openfga");
        return builder;
    }
}

/// <summary>Healthy when the store is ready: the server answers and the model is written.</summary>
internal sealed class OpenFgaHealthCheck(AccessStore store) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            await store.EnsureReadyAsync(cancellationToken);
            await store.ReadAsync(null, null, AccessModel.Company, cancellationToken);
            return HealthCheckResult.Healthy();
        }
        catch (Exception e) when (e is HttpRequestException or OpenFga.Sdk.Exceptions.FgaApiError or TaskCanceledException)
        {
            return HealthCheckResult.Unhealthy(e.Message, e);
        }
    }
}
