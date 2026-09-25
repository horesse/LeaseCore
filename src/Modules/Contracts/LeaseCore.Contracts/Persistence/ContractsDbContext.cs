using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Scoping;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Contracts.Persistence;

public sealed class ContractsDbContext(DbContextOptions<ContractsDbContext> options, UnitScope unitScope)
    : ModuleDbContext(options, unitScope, ContractsModule.Schema)
{
    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ContractsDbContext).Assembly);
}
