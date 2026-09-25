using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Reference.Persistence;
using Microsoft.Extensions.Hosting;

namespace LeaseCore.Reference;

/// <summary>Справочники НСИ, курсы валют, индексы, календарь (REF-*).</summary>
public static class ReferenceModule
{
    /// <summary>PostgreSQL schema owned by this module.</summary>
    public const string Schema = "reference";

    public static IHostApplicationBuilder AddReferenceModule(this IHostApplicationBuilder builder)
    {
        builder.AddModuleDbContext<ReferenceDbContext>(Schema);
        return builder;
    }
}
