using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Scoping;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Products.Persistence;

public sealed class ProductsDbContext(DbContextOptions<ProductsDbContext> options, UnitScope unitScope)
    : ModuleDbContext(options, unitScope, ProductsModule.Schema)
{
    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ProductsDbContext).Assembly);
}
