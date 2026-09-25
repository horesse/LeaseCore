using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Parties.Persistence;

public sealed class PartiesDbContext(DbContextOptions<PartiesDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(PartiesModule.Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(PartiesDbContext).Assembly);
    }
}
