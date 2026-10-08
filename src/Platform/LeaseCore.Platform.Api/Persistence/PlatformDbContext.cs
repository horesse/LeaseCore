using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Platform.Api.Domain;
using LeaseCore.Platform.Api.Provisioning;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Platform.Api.Persistence;

/// <summary>
/// The platform's catalog (docs/platform.md): schema <c>catalog</c> of the database <c>platform</c>. LeaseCore reads only the
/// view <see cref="LeaseCore.Infrastructure.Tenancy.PlatformCatalog.View"/>, which the migrations keep in step with the tables.
/// </summary>
public sealed class PlatformDbContext(DbContextOptions<PlatformDbContext> options) : DbContext(options)
{
    public const string Schema = "catalog";

    public DbSet<Plan> Plans => Set<Plan>();

    public DbSet<Tenant> Tenants => Set<Tenant>();

    public DbSet<JournalEntry> Journal => Set<JournalEntry>();

    /// <summary>The provisioning sagas: one per company, kept after it is done for the card's «Подготовка».</summary>
    public DbSet<TenantProvisioning> Provisionings => Set<TenantProvisioning>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<Plan>(b =>
        {
            b.HasKey(p => p.Code);
            b.Property(p => p.Code).HasMaxLength(30);
            b.Property(p => p.Name).HasMaxLength(100);
            b.Property(p => p.MonthlyPrice).HasPrecision(12, 2);
            b.Ignore(p => p.Features);
            b.Property<List<PlanFeature>>("_features").HasColumnName("features").HasJsonbConversion();
        });

        modelBuilder.Entity<Tenant>(b =>
        {
            b.HasKey(t => t.Id);
            b.Property(t => t.Id).HasMaxLength(30);
            b.Property(t => t.Name).HasMaxLength(200);
            b.Property(t => t.Status).HasConversion<string>().HasMaxLength(20);
            b.Property(t => t.Reason).HasMaxLength(500);
            b.Property(t => t.PlanCode).HasMaxLength(30);
            b.Property(t => t.Cluster).HasMaxLength(60);
            b.Property(t => t.Database).HasMaxLength(63);
            b.Property(t => t.Bucket).HasMaxLength(63);
            b.Property(t => t.AdminEmail).HasMaxLength(200);
            b.Property(t => t.AdminLastName).HasMaxLength(100);
            b.Property(t => t.AdminFirstName).HasMaxLength(100);
            b.Property(t => t.AdminMiddleName).HasMaxLength(100);
            b.Property(t => t.AdminPersonnelNumber).HasMaxLength(20);
            b.Property(t => t.CreatedBy).HasMaxLength(100);
            b.Ignore(t => t.Extras);
            b.Ignore(t => t.History);
            b.Property<List<TenantExtra>>("_extras").HasColumnName("extras").HasJsonbConversion();
            b.Property<List<TenantStatusChange>>("_history").HasColumnName("history").HasJsonbConversion();
            b.HasOne<Plan>().WithMany().HasForeignKey(t => t.PlanCode).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(t => t.Status);
            b.HasIndex(t => t.Name).IsUnique();
        });

        modelBuilder.Entity<JournalEntry>(b =>
        {
            b.ToTable("journal");
            b.Property(j => j.Id).UseIdentityByDefaultColumn();
            b.Property(j => j.Actor).HasMaxLength(100);
            b.Property(j => j.TenantId).HasMaxLength(30);
            b.Property(j => j.Action).HasMaxLength(60);
            b.Property(j => j.Details).HasMaxLength(2000);
            b.HasIndex(j => j.At);
            b.HasIndex(j => new { j.TenantId, j.At });
        });

        modelBuilder.Entity<TenantProvisioning>(b =>
        {
            b.ToTable("provisioning");
            b.HasKey(p => p.Id);
            b.Property(p => p.Id).HasMaxLength(30);
            b.Property(p => p.Step).HasConversion<string>().HasMaxLength(20);
            b.Property(p => p.Error).HasMaxLength(4000);
        });
    }
}
