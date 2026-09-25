using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Reference.Persistence;

public sealed class ReferenceDbContext(DbContextOptions<ReferenceDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(ReferenceModule.Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ReferenceDbContext).Assembly);
    }
}
