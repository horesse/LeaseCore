using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Catalog.Persistence;
using Microsoft.Extensions.Hosting;

namespace LeaseCore.Catalog;

/// <summary>Характеристики, виды имущества, версии схем (CHR-*).</summary>
public static class CatalogModule
{
    /// <summary>PostgreSQL schema owned by this module.</summary>
    public const string Schema = "catalog";

    public static IHostApplicationBuilder AddCatalogModule(this IHostApplicationBuilder builder)
    {
        builder.AddModuleDbContext<CatalogDbContext>(Schema);
        return builder;
    }
}
