using Hindsight;
using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Reference.Domain;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Reference.Persistence;

/// <summary>Reference data is shared by the whole tenant: nothing here is unit-scoped (ORG-3).</summary>
public sealed class ReferenceDbContext(DbContextOptions<ReferenceDbContext> options, UnitScope unitScope)
    : ModuleDbContext(options, unitScope, ReferenceModule.Schema)
{
    public DbSet<ReferenceDictionary> Dictionaries => Set<ReferenceDictionary>();

    public DbSet<DictionaryEntry> Entries => Set<DictionaryEntry>();

    public DbSet<ExchangeRate> ExchangeRates => Set<ExchangeRate>();

    public DbSet<CalendarDay> CalendarDays => Set<CalendarDay>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ReferenceDictionary>(b =>
        {
            b.ToTable("dictionaries");
            b.Property(d => d.Id).UseIdentityByDefaultColumn();
            b.Property(d => d.Code).HasMaxLength(64);
            b.Property(d => d.Name).HasMaxLength(200);
            b.HasIndex(d => d.Code).IsUnique();
        });

        modelBuilder.Entity<DictionaryEntry>(b =>
        {
            b.ToTable("dictionary_entries");
            b.Property(e => e.Id).UseIdentityByDefaultColumn();
            b.Property(e => e.Code).HasMaxLength(64);
            b.Property(e => e.Name).HasMaxLength(400);
            b.HasIndex(e => new { e.DictionaryId, e.Code, e.ValidFrom }).IsUnique();
            b.HasOne<ReferenceDictionary>().WithMany().HasForeignKey(e => e.DictionaryId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<DictionaryEntry>().WithMany().HasForeignKey(e => e.ParentId).OnDelete(DeleteBehavior.Restrict);
            b.IsTemporal(t => t.HasPeriodStart(TemporalColumns.From).HasPeriodEnd(TemporalColumns.To));
        });

        modelBuilder.Entity<ExchangeRate>(b =>
        {
            b.Property(r => r.Id).UseIdentityByDefaultColumn();
            b.Property(r => r.CurrencyCode).HasMaxLength(3).IsFixedLength();
            b.Property(r => r.Rate).HasPrecision(18, 6);
            b.Property(r => r.Source).HasConversion<string>().HasMaxLength(10);
            b.HasIndex(r => new { r.CurrencyCode, r.Date }).IsUnique();
            b.Ignore(r => r.PerUnit);
            b.IsTemporal(t => t.HasPeriodStart(TemporalColumns.From).HasPeriodEnd(TemporalColumns.To));
        });

        modelBuilder.Entity<CalendarDay>(b =>
        {
            b.ToTable("calendar_days");
            b.Property(d => d.Id).UseIdentityByDefaultColumn();
            b.Property(d => d.Kind).HasConversion<string>().HasMaxLength(12);
            b.Property(d => d.Name).HasMaxLength(200);
            b.HasIndex(d => d.Date).IsUnique();
        });
    }
}
