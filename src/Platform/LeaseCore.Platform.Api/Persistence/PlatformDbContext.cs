using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Platform.Api.Backups;
using LeaseCore.Platform.Api.Clusters;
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

    /// <summary>The registry of the database clusters (C1, C2).</summary>
    public DbSet<Cluster> Clusters => Set<Cluster>();

    public DbSet<JournalEntry> Journal => Set<JournalEntry>();

    public DbSet<Invoice> Invoices => Set<Invoice>();

    /// <summary>The sums that wait for the next invoice of their company.</summary>
    public DbSet<Charge> Charges => Set<Charge>();

    /// <summary>LeaseCore's last measurement of every company and month.</summary>
    public DbSet<TenantUsage> Usage => Set<TenantUsage>();

    /// <summary>The sequence of the invoices' numbers.</summary>
    public const string InvoiceNumbers = "invoice_numbers";

    /// <summary>The provisioning sagas: one per company, kept after it is done for the card's «Подготовка».</summary>
    public DbSet<TenantProvisioning> Provisionings => Set<TenantProvisioning>();

    /// <summary>The moves of companies between clusters, kept after they end for the cards.</summary>
    public DbSet<TenantMove> Moves => Set<TenantMove>();

    /// <summary>The restores of companies' databases at a moment, kept after they end for the cards and the purge.</summary>
    public DbSet<TenantRestore> Restores => Set<TenantRestore>();

    /// <summary>The deletions of closed companies' data, kept after they end for the card and the journal.</summary>
    public DbSet<TenantDeletion> Deletions => Set<TenantDeletion>();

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
            b.Ignore(p => p.Quotas);
            b.Property<List<PlanQuota>>("_quotas").HasColumnName("quotas").HasJsonbConversion();
            b.Property(p => p.Archived).HasDefaultValue(false);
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
            b.Property(t => t.Role).HasMaxLength(63);
            b.Property(t => t.AdminEmail).HasMaxLength(200);
            b.Property(t => t.AdminLastName).HasMaxLength(100);
            b.Property(t => t.AdminFirstName).HasMaxLength(100);
            b.Property(t => t.AdminMiddleName).HasMaxLength(100);
            b.Property(t => t.AdminPersonnelNumber).HasMaxLength(20);
            b.Property(t => t.CreatedBy).HasMaxLength(100);
            b.Property(t => t.PlanName).HasMaxLength(100);
            b.Property(t => t.Quotas).HasJsonbObjectConversion();
            b.Property(t => t.Payer!).HasJsonbObjectConversion();
            b.Property(t => t.Hold!).HasJsonbObjectConversion();
            b.Ignore(t => t.Extras);
            b.Ignore(t => t.History);
            b.Property<List<TenantExtra>>("_extras").HasColumnName("extras").HasJsonbConversion();
            b.Ignore(t => t.QuotaExtras);
            b.Property<List<QuotaExtra>>("_quotaExtras").HasColumnName("quota_extras").HasJsonbConversion();
            b.Property<List<TenantStatusChange>>("_history").HasColumnName("history").HasJsonbConversion();
            b.HasOne<Plan>().WithMany().HasForeignKey(t => t.PlanCode).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Cluster>().WithMany().HasForeignKey(t => t.Cluster).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(t => t.Status);
            b.HasIndex(t => t.Name).IsUnique();
        });

        modelBuilder.Entity<Cluster>(b =>
        {
            b.HasKey(c => c.Id);
            b.Property(c => c.Id).HasMaxLength(60);
            b.Property(c => c.Name).HasMaxLength(100);
            b.Property(c => c.Tier).HasConversion<string>().HasMaxLength(20);
            b.Property(c => c.Location).HasMaxLength(100);
            b.Property(c => c.Note).HasMaxLength(500);
            b.Property(c => c.SealedConnection).HasMaxLength(2000);
            b.Property(c => c.SealedStorage).HasMaxLength(2000);
            b.Property(c => c.SealedSearch).HasMaxLength(2000);
            b.Property(c => c.ConnectionDisplay).HasMaxLength(300);
            b.Property(c => c.Pooler).HasMaxLength(260);
            b.Property(c => c.StorageDisplay).HasMaxLength(260);
            b.Property(c => c.SearchDisplay).HasMaxLength(260);
            b.Property(c => c.Settings).HasJsonbObjectConversion();
            b.Property(c => c.CreatedBy).HasMaxLength(100);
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

        modelBuilder.HasSequence<long>(InvoiceNumbers);
        modelBuilder.Entity<Invoice>(b =>
        {
            b.Property(i => i.Id).UseIdentityByDefaultColumn();
            b.Property(i => i.Number).HasMaxLength(30);
            b.Property(i => i.TenantId).HasMaxLength(30);
            b.Property(i => i.Status).HasConversion<string>().HasMaxLength(20);
            b.Property(i => i.Net).HasPrecision(12, 2);
            b.Property(i => i.Vat).HasPrecision(12, 2);
            b.Property(i => i.Total).HasPrecision(12, 2);
            b.Property(i => i.Reference).HasMaxLength(500);
            b.Property(i => i.ClosedBy).HasMaxLength(100);
            b.Property(i => i.Payer!).HasJsonbObjectConversion();
            b.Ignore(i => i.Lines);
            b.Property<List<InvoiceLine>>("_lines").HasColumnName("lines").HasJsonbConversion();
            b.HasIndex(i => i.Number).IsUnique();
            b.HasIndex(i => i.Status);

            // One invoice a month per company; a voided one leaves room for its replacement.
            b.HasIndex(i => new { i.TenantId, i.Period }).IsUnique().HasFilter("status <> 'Void'");
            b.HasOne<Tenant>().WithMany().HasForeignKey(i => i.TenantId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Charge>(b =>
        {
            b.Property(c => c.Id).UseIdentityByDefaultColumn();
            b.Property(c => c.TenantId).HasMaxLength(30);
            b.Property(c => c.Kind).HasConversion<string>().HasMaxLength(20);
            b.Property(c => c.Text).HasMaxLength(300);
            b.Property(c => c.Amount).HasPrecision(12, 2);
            b.Property(c => c.By).HasMaxLength(100);
            b.Property(c => c.InvoiceNumber).HasMaxLength(30);
            b.HasIndex(c => new { c.TenantId, c.InvoiceNumber });
            b.HasOne<Tenant>().WithMany().HasForeignKey(c => c.TenantId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<TenantUsage>(b =>
        {
            b.ToTable("usage");
            b.HasKey(u => new { u.TenantId, u.Month });
            b.Property(u => u.TenantId).HasMaxLength(30);
            b.Property(u => u.Values).HasJsonbObjectConversion();
            b.HasOne<Tenant>().WithMany().HasForeignKey(u => u.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TenantProvisioning>(b =>
        {
            b.ToTable("provisioning");
            b.HasKey(p => p.Id);
            b.Property(p => p.Id).HasMaxLength(30);
            b.Property(p => p.Step).HasConversion<string>().HasMaxLength(20);
            b.Property(p => p.Error).HasMaxLength(4000);
        });

        modelBuilder.Entity<TenantDeletion>(b =>
        {
            b.ToTable("deletions");
            b.HasKey(d => d.Id);
            b.Property(d => d.Id).HasMaxLength(30);
            b.Property(d => d.Step).HasConversion<string>().HasMaxLength(20);
            b.Property(d => d.Why).HasMaxLength(500);
            b.Property(d => d.Error).HasMaxLength(4000);
            b.Property(d => d.StartedBy).HasMaxLength(100);
            b.HasOne<Tenant>().WithMany().HasForeignKey(d => d.Id).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<TenantMove>(b =>
        {
            b.ToTable("moves");
            b.HasKey(m => m.Id);
            b.Property(m => m.Id).HasMaxLength(60);
            b.Property(m => m.TenantId).HasMaxLength(30);
            b.Property(m => m.FromCluster).HasMaxLength(60);
            b.Property(m => m.ToCluster).HasMaxLength(60);
            b.Property(m => m.Database).HasMaxLength(63);
            b.Property(m => m.Step).HasConversion<string>().HasMaxLength(20);
            b.Property(m => m.Error).HasMaxLength(4000);
            b.Property(m => m.FrozenAt).HasMaxLength(30);
            b.Property(m => m.StartedBy).HasMaxLength(100);
            b.HasIndex(m => new { m.TenantId, m.StartedAt });
            b.HasOne<Tenant>().WithMany().HasForeignKey(m => m.TenantId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<TenantRestore>(b =>
        {
            b.ToTable("restores");
            b.HasKey(r => r.Id);
            b.Property(r => r.Id).HasMaxLength(40);
            b.Property(r => r.TenantId).HasMaxLength(30);
            b.Property(r => r.Cluster).HasMaxLength(60);
            b.Property(r => r.Database).HasMaxLength(63);
            b.Property(r => r.CopyDatabase).HasMaxLength(63);
            b.Property(r => r.Mode).HasConversion<string>().HasMaxLength(20);
            b.Property(r => r.Reason).HasMaxLength(500);
            b.Property(r => r.Step).HasConversion<string>().HasMaxLength(20);
            b.Property(r => r.Progress).HasMaxLength(500);
            b.Property(r => r.Error).HasMaxLength(4000);
            b.Property(r => r.StartedBy).HasMaxLength(100);
            b.Ignore(r => r.Leftover);
            b.Ignore(r => r.Request);
            b.HasIndex(r => new { r.TenantId, r.StartedAt });
            b.HasOne<Tenant>().WithMany().HasForeignKey(r => r.TenantId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
