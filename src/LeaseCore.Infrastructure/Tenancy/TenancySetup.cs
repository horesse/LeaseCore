using System.Net;
using Finbuckle.MultiTenant;
using Finbuckle.MultiTenant.AspNetCore.Extensions;
using Finbuckle.MultiTenant.Extensions;
using LeaseCore.Infrastructure.Security;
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

        var multiTenant = builder.Services.AddMultiTenant<LeaseCoreTenant>()
            .WithInMemoryStore(store =>
            {
                foreach (var tenant in catalog.All)
                {
                    store.Tenants.Add(tenant);
                }
            });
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

    /// <summary>
    /// Finds the request's tenant before anything else runs. An API request (<c>/api</c>) with no tenant answers 404
    /// <c>TENANT_NOT_FOUND</c>; the SPA's files and the health endpoints need none.
    /// </summary>
    public static IApplicationBuilder UseTenancy(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (app.ApplicationServices.GetRequiredService<TenancySettings>().TrustForwardedHost)
        {
            var forwarded = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedHost | ForwardedHeaders.XForwardedProto };

            // The proxy is the SPA's container or the ingress inside the cluster; its address is not known in advance.
            forwarded.KnownIPNetworks.Clear();
            forwarded.KnownProxies.Clear();
            app.UseForwardedHeaders(forwarded);
        }

        app.UseMultiTenant();
        return app.Use(async (context, next) =>
        {
            if (IsApi(context) && context.RequestServices.GetRequiredService<CurrentTenant>().Value is null)
            {
                await Problem(context, StatusCodes.Status404NotFound, TenantProblems.NotFound, "Такой компании в LeaseCore нет", $"Адрес {context.Request.Host.Host} не принадлежит ни одной компании.");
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
}
