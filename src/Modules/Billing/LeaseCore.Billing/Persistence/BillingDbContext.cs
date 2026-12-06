using LeaseCore.Billing.Domain;
using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Scoping;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Billing.Persistence;

public sealed class BillingDbContext(DbContextOptions<BillingDbContext> options, UnitScope unitScope)
    : ModuleDbContext(options, unitScope, BillingModule.Schema)
{
    public DbSet<Account> Accounts => Set<Account>();

    public DbSet<Charge> Charges => Set<Charge>();

    public DbSet<Payment> Payments => Set<Payment>();

    public DbSet<Allocation> Allocations => Set<Allocation>();

    public DbSet<LedgerReplay> Replays => Set<LedgerReplay>();

    public DbSet<Refund> Refunds => Set<Refund>();
    public DbSet<CollectionContact> CollectionContacts => Set<CollectionContact>();

    /// <summary>
    /// Locks the account's row until the transaction ends, so two replays of one ledger (a payment and the penalty job)
    /// never interleave. Call it inside a transaction.
    /// </summary>
    public async Task LockAccountAsync(long accountId, CancellationToken ct)
    {
        if (Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("An account is locked only inside a transaction.");
        }

        await Database.ExecuteSqlAsync($"select 1 from billing.accounts where id = {accountId} for update", ct);
    }

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("ltree");

        modelBuilder.Entity<CollectionContact>(b =>
        {
            b.Property(c => c.Method).HasConversion<string>().HasMaxLength(20);
            b.Property(c => c.Note).HasMaxLength(1000);
            b.Property(c => c.NextStep).HasMaxLength(500);
            b.Property(c => c.PromiseAmount).HasPrecision(18, 2);
            b.HasIndex(c => new { c.AccountId, c.Id });
            b.HasOne<Account>().WithMany().HasForeignKey(c => c.AccountId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Account>(b =>
        {
            b.Property(a => a.Id).UseIdentityByDefaultColumn();
            b.HasIndex(a => a.ContractId).IsUnique();
            b.Property(a => a.ContractNumber).HasMaxLength(60);
            b.HasIndex(a => a.ContractNumber).IsUnique();
            b.Property(a => a.ClientName).HasMaxLength(500);
            b.Property(a => a.ClientUnp).HasMaxLength(20);
            b.HasIndex(a => a.ClientUnp);
            b.Property(a => a.Currency).HasMaxLength(3);
            b.Property(a => a.Strategy).HasConversion<string>().HasMaxLength(30);
            b.HasIndex(a => a.OwnerUnitPath).HasMethod("gist");
        });

        modelBuilder.Entity<Charge>(b =>
        {
            b.Property(c => c.Id).UseIdentityByDefaultColumn();
            b.Property(c => c.Kind).HasConversion<string>().HasMaxLength(20);
            b.HasIndex(c => new { c.AccountId, c.DueDate });

            // PAY-1: one charge per schedule line of a revision; PAY-5: one live penalty per day, whoever accrues it.
            b.HasIndex(c => new { c.AccountId, c.RevisionId, c.Kind, c.Number }).IsUnique().HasFilter("revision_id is not null");
            b.HasIndex(c => new { c.AccountId, c.DueDate }, "ix_charges_one_penalty_per_day").IsUnique().HasFilter("kind = 'Penalty' and cancelled_at is null");
            b.HasOne<Account>().WithMany().HasForeignKey(c => c.AccountId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Payment>(b =>
        {
            b.Property(p => p.Id).UseIdentityByDefaultColumn();
            b.Property(p => p.Source).HasConversion<string>().HasMaxLength(20);
            b.Property(p => p.StatementFile).HasMaxLength(255);
            b.Property(p => p.ExternalId).HasMaxLength(200);
            b.HasIndex(p => p.ExternalId).IsUnique();
            b.Property(p => p.Currency).HasMaxLength(3);
            b.Property(p => p.PayerName).HasMaxLength(500);
            b.Property(p => p.PayerUnp).HasMaxLength(20);
            b.Property(p => p.Purpose).HasMaxLength(1000);
            b.Property(p => p.DocumentNumber).HasMaxLength(50);
            b.Property(p => p.ContractNumber).HasMaxLength(60);
            b.Property(p => p.MatchedBy).HasConversion<string>().HasMaxLength(20);
            b.Property(p => p.ContractCurrency).HasMaxLength(3);
            b.Property(p => p.PaymentRate).HasPrecision(18, 8);
            b.Property(p => p.ContractRate).HasPrecision(18, 8);
            b.Property(p => p.State).HasConversion<string>().HasMaxLength(20);
            b.Property(p => p.CreatedBy).HasMaxLength(100);
            b.Property(p => p.CreatedByName).HasMaxLength(200);
            b.Property(p => p.ReversedByName).HasMaxLength(200);
            b.Property(p => p.ReversalReason).HasMaxLength(500);
            b.HasIndex(p => p.AccountId);
            b.HasIndex(p => p.ValueDate);
            b.HasIndex(p => p.State);
            b.HasIndex(p => p.OwnerUnitPath).HasMethod("gist");
            b.HasOne<Account>().WithMany().HasForeignKey(p => p.AccountId).OnDelete(DeleteBehavior.Restrict);
            b.Property(p => p.Refunded).HasPrecision(18, 2);
            b.HasIndex(p => p.ParentId);
            b.HasOne<Payment>().WithMany().HasForeignKey(p => p.ParentId).OnDelete(DeleteBehavior.Restrict);
            b.Ignore(p => p.IsReversed);
            b.Ignore(p => p.Rate);
            b.Ignore(p => p.NetContractAmount);
            b.Ignore(p => p.Unallocated);
        });

        modelBuilder.Entity<Allocation>(b =>
        {
            b.Property(a => a.Id).UseIdentityByDefaultColumn();
            b.Property(a => a.PaymentCurrency).HasMaxLength(3);
            b.Property(a => a.Rate).HasPrecision(28, 12);
            b.Property(a => a.Reason).HasMaxLength(500);
            b.HasIndex(a => new { a.AccountId, a.Date });
            b.HasIndex(a => a.PaymentId);
            b.HasIndex(a => a.ChargeId);

            // PAY-7: an allocation is reversed once.
            b.HasIndex(a => a.Reverses).IsUnique();
            b.HasOne<Account>().WithMany().HasForeignKey(a => a.AccountId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Payment>().WithMany().HasForeignKey(a => a.PaymentId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Charge>().WithMany().HasForeignKey(a => a.ChargeId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Allocation>().WithOne().HasForeignKey<Allocation>(a => a.Reverses).OnDelete(DeleteBehavior.Restrict);
            b.Ignore(a => a.IsReversal);
        });

        modelBuilder.Entity<Refund>(b =>
        {
            b.Property(r => r.Id).UseIdentityByDefaultColumn();
            b.Property(r => r.Amount).HasPrecision(18, 2);
            b.Property(r => r.BynAmount).HasPrecision(18, 2);
            b.Property(r => r.Reason).HasMaxLength(500);
            b.Property(r => r.CreatedBy).HasMaxLength(100);
            b.Property(r => r.CreatedByName).HasMaxLength(200);
            b.HasIndex(r => r.AccountId);
            b.HasOne<Account>().WithMany().HasForeignKey(r => r.AccountId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<LedgerReplay>(b =>
        {
            b.ToTable("replays");
            b.Property(r => r.Id).UseIdentityByDefaultColumn();
            b.Property(r => r.Cause).HasConversion<string>().HasMaxLength(20);
            b.HasIndex(r => r.AccountId);
            b.HasOne<Account>().WithMany().HasForeignKey(r => r.AccountId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
