using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Printing;
using LeaseCore.Infrastructure.Auditing;
using LeaseCore.Infrastructure.Locks;
using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Scoping;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Contracts.Persistence;

public sealed class ContractsDbContext(DbContextOptions<ContractsDbContext> options, UnitScope unitScope)
    : ModuleDbContext(options, unitScope, ContractsModule.Schema)
{
    public DbSet<Contract> Contracts => Set<Contract>();

    public DbSet<Revision> Revisions => Set<Revision>();

    /// <summary>CTR-6: drafts of supplementary agreements and their versions.</summary>
    public DbSet<RevisionDraft> RevisionDrafts => Set<RevisionDraft>();

    public DbSet<RevisionDraftVersion> RevisionDraftVersions => Set<RevisionDraftVersion>();

    public DbSet<ContractNumberCounter> NumberCounters => Set<ContractNumberCounter>();

    /// <summary>DOC-3: documents printed from contract revisions.</summary>
    public DbSet<PrintedDocument> PrintedDocuments => Set<PrintedDocument>();

    /// <summary>
    /// CTR-2: the next value of the counter under <paramref name="key"/>. The upsert locks the counter's row until the
    /// transaction ends, so concurrent conclusions under one key take numbers one after another, and a transaction
    /// that rolls back gives its number back: there are no gaps. Call it inside the transaction that saves the contract.
    /// </summary>
    public async Task<long> NextNumberAsync(string key, CancellationToken ct)
    {
        if (Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("A contract number is taken only inside the transaction that saves the contract.");
        }

        var values = await Database.SqlQuery<long>($"""
            insert into contracts.contract_number_counters (key, last_value) values ({key}, 1)
            on conflict (key) do update set last_value = contract_number_counters.last_value + 1
            returning last_value as "Value"
            """).ToListAsync(ct);
        return values.Single();
    }

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.MapEditLocks();
        modelBuilder.HasPostgresExtension("ltree");

        modelBuilder.Entity<Contract>(b =>
        {
            b.Property(c => c.Id).UseIdentityByDefaultColumn();
            b.Property(c => c.Number).HasMaxLength(60);
            b.HasIndex(c => c.Number).IsUnique();
            b.Property(c => c.ApplicationNumber).HasMaxLength(20);

            // CTR-1: one contract per application, also when two managers conclude it at the same moment.
            b.HasIndex(c => c.ApplicationId).IsUnique();
            b.Property(c => c.ProductName).HasMaxLength(200);
            b.Property(c => c.ClientName).HasMaxLength(500);
            b.Property(c => c.Currency).HasMaxLength(3);
            b.Property(c => c.Status).HasConversion<string>().HasMaxLength(20);
            b.Property(c => c.Compliance).HasConversion<string>().HasMaxLength(20);
            b.Property(c => c.Version).IsConcurrencyToken();
            b.Property(c => c.History).HasJsonbConversion();
            b.Property(c => c.ConcludedBy).HasMaxLength(100);
            b.Property(c => c.ConcludedByName).HasMaxLength(200);
            b.HasIndex(c => c.OwnerUnitPath).HasMethod("gist");
            b.HasIndex(c => c.PartnerIds).HasMethod("gin");
            b.HasIndex(c => c.ClientId);
            b.HasIndex(c => c.Status);
            b.Ignore(c => c.IsClosed);
        });

        modelBuilder.Entity<Revision>(b =>
        {
            b.ToTable("revisions");
            b.Property(r => r.Id).UseIdentityByDefaultColumn();
            b.Property(r => r.Kind).HasConversion<string>().HasMaxLength(30);
            b.Property(r => r.Snapshot).HasJsonbObjectConversion();
            b.Property(r => r.Schedule).HasJsonbObjectConversion();
            b.Property(r => r.SignedBy).HasMaxLength(100);
            b.Property(r => r.SignedByName).HasMaxLength(200);
            b.Property(r => r.Basis).HasMaxLength(1000);
            b.HasIndex(r => new { r.ContractId, r.Number }).IsUnique();
            b.HasOne<Contract>().WithMany().HasForeignKey(r => r.ContractId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<RevisionDraft>(b =>
        {
            b.ToTable("revision_drafts");
            b.Property(d => d.Id).UseIdentityByDefaultColumn();
            b.Property(d => d.Kind).HasConversion<string>().HasMaxLength(30);
            b.Property(d => d.Status).HasConversion<string>().HasMaxLength(20);
            b.Property(d => d.LastVersion).IsConcurrencyToken();
            b.Property(d => d.CreatedBy).HasMaxLength(100);
            b.Property(d => d.CreatedByName).HasMaxLength(200);

            // CTR-6: a contract has at most one open draft, also when two managers open one at the same moment.
            b.HasIndex(d => d.ContractId).IsUnique().HasFilter("status = 'Open'");
            b.HasOne<Contract>().WithMany().HasForeignKey(d => d.ContractId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Revision>().WithMany().HasForeignKey(d => d.BaseRevisionId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<RevisionDraftVersion>(b =>
        {
            b.ToTable("revision_draft_versions");
            b.Property(v => v.Id).UseIdentityByDefaultColumn();
            b.Property(v => v.Payload).HasJsonbObjectConversion();
            b.Property(v => v.CreatedBy).HasMaxLength(100);
            b.Property(v => v.CreatedByName).HasMaxLength(200);
            b.HasIndex(v => new { v.DraftId, v.Number }).IsUnique();
            b.HasOne<RevisionDraft>().WithMany().HasForeignKey(v => v.DraftId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PrintedDocument>(b =>
        {
            b.ToTable("printed_documents");
            b.Property(d => d.Id).UseIdentityByDefaultColumn();
            b.Property(d => d.Type).HasConversion<string>().HasMaxLength(30);
            b.Property(d => d.TemplateName).HasMaxLength(200);
            b.Property(d => d.FileName).HasMaxLength(255);
            b.Property(d => d.StorageKey).HasMaxLength(200);
            b.Property(d => d.PrintedBy).HasMaxLength(100);
            b.Property(d => d.PrintedByName).HasMaxLength(200);
            b.HasIndex(d => d.ContractId);
            b.HasOne<Contract>().WithMany().HasForeignKey(d => d.ContractId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Revision>().WithMany().HasForeignKey(d => d.RevisionId).OnDelete(DeleteBehavior.Restrict);
            b.Ignore(d => d.VisibleToPartner);
        });

        modelBuilder.Entity<ContractNumberCounter>(b =>
        {
            b.ToTable("contract_number_counters");
            b.HasKey(c => c.Key);
            b.Property(c => c.Key).HasMaxLength(60);
        });
    }
}

/// <summary>CTR-2: the last number taken under a counter key, see <see cref="ContractsDbContext.NextNumberAsync"/>.</summary>
[NotAudited("A number counter; the contract that took the number is audited.")]
public sealed class ContractNumberCounter
{
    public string Key { get; set; } = null!;

    public long LastValue { get; set; }
}
