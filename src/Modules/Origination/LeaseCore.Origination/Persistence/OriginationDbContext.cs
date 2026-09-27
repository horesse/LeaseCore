using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Origination.Domain;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Origination.Persistence;

public sealed class OriginationDbContext(DbContextOptions<OriginationDbContext> options, UnitScope unitScope)
    : ModuleDbContext(options, unitScope, OriginationModule.Schema)
{
    /// <summary>Sequence behind application numbers. Gaps are fine for applications (unlike contracts, CTR-2).</summary>
    public const string NumberSequence = "application_numbers";

    public DbSet<Application> Applications => Set<Application>();

    public DbSet<ApplicationFile> Files => Set<ApplicationFile>();

    /// <summary>The next application number, e.g. «З-2026-000231».</summary>
    public async Task<string> NextNumberAsync(DateOnly date, CancellationToken ct)
    {
        var next = await Database
            .SqlQueryRaw<long>($"select nextval('{OriginationModule.Schema}.{NumberSequence}') as \"Value\"")
            .SingleAsync(ct);
        return $"З-{date.Year}-{next:D6}";
    }

    /// <summary>
    /// CMN-2: holds the application's row until the transaction ends, so concurrent uploads count its files one after
    /// another and together never pass the per-application limits.
    /// </summary>
    public async Task LockApplicationAsync(long applicationId, CancellationToken ct)
    {
        if (Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("An application is locked only inside a transaction.");
        }

        await Database.ExecuteSqlAsync($"select 1 from origination.applications where id = {applicationId} for update", ct);
    }

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.MapEditLocks();
        modelBuilder.HasPostgresExtension("ltree");
        modelBuilder.HasSequence<long>(NumberSequence);

        modelBuilder.Entity<Application>(b =>
        {
            b.Property(a => a.Id).UseIdentityByDefaultColumn();
            b.Property(a => a.Number).HasMaxLength(20);
            b.HasIndex(a => a.Number).IsUnique();
            b.Property(a => a.Status).HasConversion<string>().HasMaxLength(20);
            b.Property(a => a.Version).IsConcurrencyToken();
            b.Property(a => a.ProductName).HasMaxLength(200);
            b.Property(a => a.Document).HasJsonbObjectConversion();
            b.Property(a => a.ClientName).HasMaxLength(500);
            b.Property(a => a.Currency).HasMaxLength(3);
            b.Property(a => a.History).HasJsonbConversion();
            b.Property(a => a.CreatedBy).HasMaxLength(100);
            b.Property(a => a.CreatedByName).HasMaxLength(200);
            b.HasIndex(a => a.OwnerUnitPath).HasMethod("gist");
            b.HasIndex(a => a.PartnerIds).HasMethod("gin");
            b.HasIndex(a => a.Status);
            b.HasIndex(a => a.ClientId);
        });

        modelBuilder.Entity<ApplicationFile>(b =>
        {
            b.ToTable("application_files");
            b.Property(f => f.Id).UseIdentityByDefaultColumn();
            b.Property(f => f.Name).HasMaxLength(255);
            b.Property(f => f.Kind).HasConversion<string>().HasMaxLength(10);
            b.Property(f => f.StorageKey).HasMaxLength(200);
            b.Property(f => f.UploadedBy).HasMaxLength(100);
            b.Property(f => f.UploadedByName).HasMaxLength(200);
            b.HasIndex(f => f.ApplicationId);
            b.HasOne<Application>().WithMany().HasForeignKey(f => f.ApplicationId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
