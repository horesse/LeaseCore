using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Origination.Persistence;
using Microsoft.Extensions.Hosting;

namespace LeaseCore.Origination;

/// <summary>Заявления (APP-*).</summary>
public static class OriginationModule
{
    /// <summary>PostgreSQL schema owned by this module.</summary>
    public const string Schema = "origination";

    public static IHostApplicationBuilder AddOriginationModule(this IHostApplicationBuilder builder)
    {
        builder.AddModuleDbContext<OriginationDbContext>(Schema);
        return builder;
    }
}
