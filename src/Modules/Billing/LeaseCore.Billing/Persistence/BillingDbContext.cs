using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Scoping;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Billing.Persistence;

public sealed class BillingDbContext(DbContextOptions<BillingDbContext> options, UnitScope unitScope)
    : ModuleDbContext(options, unitScope, BillingModule.Schema)
{
    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(BillingDbContext).Assembly);
}
