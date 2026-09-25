using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Contracts.Persistence;
using Microsoft.Extensions.Hosting;

namespace LeaseCore.Contracts;

/// <summary>Договоры, редакции, версии черновиков, графики, печать (CTR-*, SCH-*, DOC-*).</summary>
public static class ContractsModule
{
    /// <summary>PostgreSQL schema owned by this module.</summary>
    public const string Schema = "contracts";

    public static IHostApplicationBuilder AddContractsModule(this IHostApplicationBuilder builder)
    {
        builder.AddModuleDbContext<ContractsDbContext>(Schema);
        return builder;
    }
}
