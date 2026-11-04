using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Scoping;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace LeaseCore.Infrastructure.Auditing;

/// <summary>
/// CMN-3: the audit journal, schema <c>audit</c>. Module contexts write into it with raw SQL from
/// <see cref="AuditInterceptor"/>; this context owns the table's migrations and reads it for <see cref="AuditLog"/>.
/// Entries are not <see cref="IUnitScoped"/>: shared data has no owner unit, so <see cref="AuditLog"/> filters by hand.
/// </summary>
public sealed class AuditDbContext(DbContextOptions<AuditDbContext> options, UnitScope unitScope)
    : ModuleDbContext(options, unitScope, SchemaName)
{
    public const string SchemaName = "audit";

    public DbSet<AuditEntry> Entries => Set<AuditEntry>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("ltree");

        modelBuilder.Entity<AuditEntry>(b =>
        {
            b.ToTable("entries");
            b.Property(e => e.Id).UseIdentityByDefaultColumn();
            b.Property(e => e.UserId).HasMaxLength(100);
            b.Property(e => e.UserName).HasMaxLength(200);
            b.Property(e => e.CorrelationId).HasMaxLength(100);
            b.Property(e => e.IpAddress).HasMaxLength(64);
            b.Property(e => e.Account).HasMaxLength(64);
            b.Property(e => e.Entity).HasMaxLength(100);
            b.Property(e => e.RootEntity).HasMaxLength(100);
            b.Property(e => e.Action).HasConversion<string>().HasMaxLength(20);
            b.Property(e => e.Changes)
                .HasColumnType("jsonb")
                .HasConversion(
                    v => System.Text.Json.JsonSerializer.Serialize(v, AuditJson.Options),
                    v => System.Text.Json.JsonSerializer.Deserialize<List<AuditChange>>(v, AuditJson.Options) ?? new List<AuditChange>(),
                    new ValueComparer<List<AuditChange>>((a, b) => ReferenceEquals(a, b), v => v.Count, v => v));
            b.HasIndex(e => new { e.RootEntity, e.RootId });
            b.HasIndex(e => new { e.Entity, e.EntityId });
            b.HasIndex(e => e.OccurredAt);
            b.HasIndex(e => e.CorrelationId);
            b.HasIndex(e => e.OwnerUnitPath).HasMethod("gist");
            b.HasIndex(e => new { e.Account, e.OccurredAt }).HasFilter("account IS NOT NULL");
        });
    }
}
