using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Scoping;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Catalog.Persistence;

public sealed class CatalogDbContext(DbContextOptions<CatalogDbContext> options, UnitScope unitScope)
    : ModuleDbContext(options, unitScope, CatalogModule.Schema)
{
    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(CatalogDbContext).Assembly);
}
