using LeaseCore.Infrastructure.Persistence;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace LeaseCore.Infrastructure.Auditing;

public static class AuditRegistration
{
    /// <summary>
    /// CMN-3: the journal's schema and reader. Register it before the modules, so its migration runs first and module
    /// seeders already have a table to write to.
    /// </summary>
    public static IHostApplicationBuilder AddAudit(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddModuleDbContext<AuditDbContext>(AuditDbContext.SchemaName);
        builder.Services.AddScoped<AuditLog>();
        return builder;
    }

    /// <summary>The journal page: staff only, a partner has no access to the audit (ORG-8).</summary>
    public static IEndpointRouteBuilder MapAuditEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/audit", (
                AuditLog log, string? entity, long? entityId, string? user, string? correlationId, DateOnly? from, DateOnly? to,
                int? page, int? pageSize, CancellationToken ct) =>
                log.SearchAsync(new AuditFilter(entity, entityId, user, correlationId, from, to), page ?? 1, pageSize ?? 50, ct))
            .WithTags("Audit")
            .RequireAuthorization(Policies.Staff);
        return app;
    }
}
