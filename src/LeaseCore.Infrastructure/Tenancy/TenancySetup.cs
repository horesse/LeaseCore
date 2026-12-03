using System.Diagnostics;
using System.Net;
using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.AspNetCore.Extensions;
using Finbuckle.MultiTenant.Extensions;
using LeaseCore.Infrastructure.Security;
using LeaseCore.SharedKernel.Tenancy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LeaseCore.Infrastructure.Tenancy;

/// <summary>How a request finds its tenant (docs/multitenancy.md): <c>Tenancy:*</c> of the configuration.</summary>
/// <param name="HostTemplate"><c>Tenancy:HostTemplate</c>: the host with <c>__tenant__</c> where the code is, <c>__tenant__.*</c> by default (<c>neman.leasecore.by</c>, <c>neman.localhost</c>).</param>
/// <param name="TenantHeader"><c>Tenancy:TenantHeader</c>: the tenant may also come in the <see cref="TenancySettings.HeaderName"/> header. For tests and local tools only: the token's organization is checked anyway.</param>
/// <param name="DefaultTenant"><c>Tenancy:DefaultTenant</c>: the tenant of a host without a tenant in it (<c>localhost</c>, an IP address). Development only.</param>
/// <param name="TrustForwardedHost"><c>Tenancy:TrustForwardedHost</c>: the API stands behind a proxy (the SPA's container, an ingress) that passes the browser's host in <c>X-Forwarded-Host</c>.</param>
public sealed record TenancySettings(string HostTemplate, bool TenantHeader, string? DefaultTenant, bool TrustForwardedHost)
{
    public const string HeaderName = "X-Tenant";

    public static TenancySettings From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var section = configuration.GetSection(TenantCatalog.Section);
        return new TenancySettings(
            section["HostTemplate"] is { Length: > 0 } template ? template : "__tenant__.*",
            section.GetValue("TenantHeader", false),
            section["DefaultTenant"] is { Length: > 0 } fallback ? fallback : null,
            section.GetValue("TrustForwardedHost", false));
    }
}

public static partial class TenancySetup
{
    /// <summary>The tenants, how a request finds its own, and the per-tenant cache keys.</summary>
    public static IHostApplicationBuilder AddTenancy(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var catalog = TenantCatalog.From(builder.Configuration);
        var settings = TenancySettings.From(builder.Configuration);
        if (settings.DefaultTenant is { } fallback && catalog.Find(fallback) is null)
        {
            throw new InvalidOperationException($"{TenantCatalog.Section}:DefaultTenant '{fallback}' is not among the tenants.");
        }

        builder.Services.AddSingleton(catalog);
        builder.Services.AddSingleton(settings);
        builder.Services.AddSingleton<CurrentTenant>();
        builder.Services.AddHealthChecks().AddCheck<TenantDatabasesHealthCheck>("tenant-databases");

        builder.Services.AddSingleton<TenantDatabases>();
        builder.Services.AddUsageMeter<DatabaseSizeMeter>();
        var multiTenant = builder.Services.AddMultiTenant<LeaseCoreTenant, string>()
            .WithStore<TenantCatalogStore>(ServiceLifetime.Singleton);
        if (settings.TenantHeader)
        {
            multiTenant.WithHeaderStrategy(TenancySettings.HeaderName);
        }

        multiTenant.WithHostStrategy(settings.HostTemplate);
        if (settings.DefaultTenant is { } defaultTenant)
        {
            // Only a host that names no tenant falls back: an unknown neman2.localhost is still not found.
            multiTenant.WithDelegateStrategy(context => Task.FromResult(
                context is HttpContext http && NamesNoTenant(http.Request.Host.Host) ? defaultTenant : null));
        }

        // A cache entry of one tenant is never an answer for another: the keys and tags get the tenant's code.
        TenantHybridCache.Decorate(builder.Services);
        return builder;
    }

    /// <summary>The catalog <see cref="AddTenancy"/> read: Wolverine and Marten are configured with the same instance.</summary>
    public static TenantCatalog Tenants(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.Services.FirstOrDefault(d => d.ServiceType == typeof(TenantCatalog))?.ImplementationInstance is TenantCatalog catalog
            ? catalog
            : throw new InvalidOperationException("Call AddTenancy first.");
    }

    /// <summary>
    /// Finds the request's tenant before anything else runs. An API request (<c>/api</c>) with no tenant answers 404
    /// <c>TENANT_NOT_FOUND</c>; the SPA's files and the health endpoints need none. Then the company's status
    /// (<see cref="TenantState.Refuses"/>): 503 while it is prepared, 403 when it is closed, 423 on a write while it is
    /// suspended. <see cref="TenantInfoPath"/> answers in every status: the web app picks its screen by it.
    /// </summary>
    public static IApplicationBuilder UseTenancy(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var settings = app.ApplicationServices.GetRequiredService<TenancySettings>();
        if (settings.TrustForwardedHost)
        {
            var forwarded = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedHost | ForwardedHeaders.XForwardedProto };

            // The proxy is the SPA's container or the ingress inside the cluster; its address is not known in advance.
            forwarded.KnownIPNetworks.Clear();
            forwarded.KnownProxies.Clear();
            app.UseForwardedHeaders(forwarded);
        }

        app.UseMultiTenant<string>();
        return app.Use(async (context, next) =>
        {
            if (!IsApi(context))
            {
                await next(context);
                return;
            }

            // A header that names no company is not found, as such a host would be: it does not fall back to the host's company.
            var current = context.RequestServices.GetRequiredService<CurrentTenant>();
            var named = settings.TenantHeader ? context.Request.Headers[TenancySettings.HeaderName].ToString() : string.Empty;
            if (current.Value is not { } tenant || (named.Length > 0 && named != tenant.Identifier))
            {
                await Problem(context, StatusCodes.Status404NotFound, TenantProblems.NotFound, "Такой компании в LeaseCore нет", $"Адрес {context.Request.Host.Host} не принадлежит ни одной компании.");
                return;
            }

            // The traces of the request say whose it is; the messages it sends carry the tenant in their envelope.
            Activity.Current?.SetTag(TenantTag, tenant.Id);
            if (!context.Request.Path.StartsWithSegments(TenantInfoPath, StringComparison.OrdinalIgnoreCase)
                && current.State!.Refuses(context.Request.Method) is { } refusal)
            {
                await Problem(context, refusal.Status, refusal.Code, refusal.Title, refusal.Detail);
                return;
            }

            await next(context);
        });
    }

    /// <summary>
    /// After authentication: a signed-in caller works only in the tenants whose Keycloak organization they are a member of
    /// (the token's <c>organization</c> claim). Otherwise 403 <c>TENANT_FORBIDDEN</c> and a line in the security log.
    /// </summary>
    public static IApplicationBuilder UseTenantMembership(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        if (context.User.Identity?.IsAuthenticated == true
            && context.RequestServices.GetRequiredService<CurrentTenant>().Value is { } tenant
            && !context.User.FindAll(OrganizationClaim).Any(c => c.Value == tenant.Identifier))
        {
            var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(SecurityLog.Category);
            SecurityLog.Denied(logger, context, $"not a member of tenant {tenant.Id}");
            await Problem(context, StatusCodes.Status403Forbidden, TenantProblems.Forbidden, "Нет доступа к этой компании", "Ваша учётная запись не входит в эту компанию.");
            return;
        }

        await next(context);
    });

    /// <summary>
    /// After authorization: an endpoint of a paid function (<see cref="RequiresFeatureAttribute"/>) answers 403
    /// <c>FEATURE_NOT_IN_PLAN</c> to a company whose plan lacks it.
    /// </summary>
    public static IApplicationBuilder UseTenantFeatures(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        if (context.GetEndpoint()?.Metadata.GetOrderedMetadata<RequiresFeatureAttribute>() is { Count: > 0 } required
            && context.RequestServices.GetRequiredService<CurrentTenant>().State is { } state
            && required.FirstOrDefault(r => !state.Has(r.Feature)) is { } missing)
        {
            await Problem(context, StatusCodes.Status403Forbidden, TenantProblems.FeatureNotInPlan, "Функция не подключена", $"Функция {missing.Feature} не входит в тариф компании.");
            return;
        }

        await next(context);
    });

    /// <summary>The anonymous endpoint of the company's name, status and plan; it answers in every status.</summary>
    public const string TenantInfoPath = "/api/tenant";

    /// <summary>The tag of the tenant's code on the request's trace.</summary>
    public const string TenantTag = "tenant.id";

    /// <summary>The claim of the Keycloak organizations of the caller (scope <c>organization:*</c>): their aliases, which are the tenant codes.</summary>
    public const string OrganizationClaim = "organization";

    private static bool IsApi(HttpContext context) => context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase);

    private static bool NamesNoTenant(string host) => !host.Contains('.', StringComparison.Ordinal) || IPAddress.TryParse(host, out _);

    private static Task Problem(HttpContext context, int status, string code, string title, string detail)
    {
        var problem = new ProblemDetails { Status = status, Title = title, Detail = detail, Type = $"https://leasecore.by/problems/{code.ToLowerInvariant().Replace('_', '-')}" };
        problem.Extensions["code"] = code;
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(problem, (System.Text.Json.JsonSerializerOptions?)null, "application/problem+json", context.RequestAborted);
    }
}

/// <summary>The codes of the answers about the tenant itself; the SPA picks its screen by them (X1–X5 of the design).</summary>
public static class TenantProblems
{
    /// <summary>404: the host names no tenant this API serves.</summary>
    public const string NotFound = "TENANT_NOT_FOUND";

    /// <summary>403: the caller's token has no membership in the tenant's organization.</summary>
    public const string Forbidden = "TENANT_FORBIDDEN";

    /// <summary>503: the company is still being prepared (X5).</summary>
    public const string Provisioning = "TENANT_PROVISIONING";

    /// <summary>403: the company is closed (X1).</summary>
    public const string Disabled = "TENANT_DISABLED";

    /// <summary>423: the company is suspended, a write is refused (X3).</summary>
    public const string ReadOnly = "TENANT_READ_ONLY";

    /// <summary>423: the platform works on the company's database (a move to another cluster), a write is refused for its duration.</summary>
    public const string Maintenance = "TENANT_MAINTENANCE";

    /// <summary>403: the endpoint belongs to a paid function the company's plan lacks (X7).</summary>
    public const string FeatureNotInPlan = "FEATURE_NOT_IN_PLAN";
}
