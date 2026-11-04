using LeaseCore.Infrastructure.Persistence;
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
        builder.Services.AddScoped<AccountJournal>();
        return builder;
    }
}
