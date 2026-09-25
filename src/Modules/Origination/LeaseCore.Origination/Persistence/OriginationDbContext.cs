using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Scoping;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Origination.Persistence;

public sealed class OriginationDbContext(DbContextOptions<OriginationDbContext> options, UnitScope unitScope)
    : ModuleDbContext(options, unitScope, OriginationModule.Schema)
{
    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(OriginationDbContext).Assembly);
}
