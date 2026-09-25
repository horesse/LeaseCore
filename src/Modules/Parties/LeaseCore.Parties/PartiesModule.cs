using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Parties.Persistence;
using Microsoft.Extensions.Hosting;

namespace LeaseCore.Parties;

/// <summary>Оргструктура, лица, роли, контакты, счета, комплаенс-статус (ORG-*, PER-*).</summary>
public static class PartiesModule
{
    /// <summary>PostgreSQL schema owned by this module.</summary>
    public const string Schema = "parties";

    public static IHostApplicationBuilder AddPartiesModule(this IHostApplicationBuilder builder)
    {
        builder.AddModuleDbContext<PartiesDbContext>(Schema);
        return builder;
    }
}
