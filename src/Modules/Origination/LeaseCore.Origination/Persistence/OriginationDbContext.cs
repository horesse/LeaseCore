using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Origination.Persistence;

public sealed class OriginationDbContext(DbContextOptions<OriginationDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(OriginationModule.Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(OriginationDbContext).Assembly);
    }
}
