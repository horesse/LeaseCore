using System.Text.Json;
using System.Text.Json.Serialization;
using Hindsight;
using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Reference.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace LeaseCore.Reference.Persistence;

/// <summary>Reference data is shared by the whole tenant: nothing here is unit-scoped (ORG-3).</summary>
public sealed class ReferenceDbContext(DbContextOptions<ReferenceDbContext> options, UnitScope unitScope)
    : ModuleDbContext(options, unitScope, ReferenceModule.Schema)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public DbSet<ReferenceDictionary> Dictionaries => Set<ReferenceDictionary>();

    public DbSet<DictionaryEntry> Entries => Set<DictionaryEntry>();

    public DbSet<ExchangeRate> ExchangeRates => Set<ExchangeRate>();

    public DbSet<CalendarDay> CalendarDays => Set<CalendarDay>();

    public DbSet<RateIndex> RateIndexes => Set<RateIndex>();

    public DbSet<RateIndexValue> RateIndexValues => Set<RateIndexValue>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ReferenceDictionary>(b =>
        {
            b.ToTable("dictionaries");
            b.Property(d => d.Id).UseIdentityByDefaultColumn();
            b.Property(d => d.Code).HasMaxLength(64);
            b.Property(d => d.Name).HasMaxLength(200);
            b.Property(d => d.Description).HasMaxLength(1000);
            b.Property(d => d.Fields)
                .HasColumnType("jsonb")
                .HasConversion(
                    f => JsonSerializer.Serialize(f, JsonOptions),
                    s => JsonSerializer.Deserialize<List<DictionaryField>>(s, JsonOptions) ?? new List<DictionaryField>(),
                    new ValueComparer<IReadOnlyList<DictionaryField>>(
                        (a, b) => a!.SequenceEqual(b!),
                        f => f.Aggregate(0, (h, x) => HashCode.Combine(h, x.GetHashCode())),
                        f => f.ToList()))
                .HasDefaultValueSql("'[]'::jsonb");
            b.HasIndex(d => d.Code).IsUnique();
        });

        modelBuilder.Entity<DictionaryEntry>(b =>
        {
            b.ToTable("dictionary_entries");
            b.Property(e => e.Id).UseIdentityByDefaultColumn();
            b.Property(e => e.Code).HasMaxLength(64);
            b.Property(e => e.Name).HasMaxLength(400);
            b.Property(e => e.Value).HasPrecision(18, 6);
            b.Property(e => e.Attributes).HasColumnType("jsonb").HasDefaultValueSql("'{}'::jsonb");
            b.Property(e => e.Synonyms).HasMaxLength(500);
            b.Ignore(e => e.AttributeValues);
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
            b.Property(r => r.Note).HasMaxLength(500);
            b.Property(r => r.EnteredBy).HasMaxLength(200);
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

        modelBuilder.Entity<RateIndex>(b =>
        {
            b.ToTable("rate_indexes");
            b.Property(i => i.Id).UseIdentityByDefaultColumn();
            b.Property(i => i.Code).HasMaxLength(32);
            b.Property(i => i.Name).HasMaxLength(200);
            b.Property(i => i.Currency).HasMaxLength(3).IsFixedLength();
            b.HasIndex(i => i.Code).IsUnique();
        });

        modelBuilder.Entity<RateIndexValue>(b =>
        {
            b.ToTable("rate_index_values");
            b.Property(v => v.Id).UseIdentityByDefaultColumn();
            b.Property(v => v.Value).HasPrecision(9, 4);
            b.Property(v => v.Basis).HasMaxLength(500);
            b.HasIndex(v => new { v.IndexId, v.Date }).IsUnique();
            b.HasOne<RateIndex>().WithMany().HasForeignKey(v => v.IndexId).OnDelete(DeleteBehavior.Restrict);
            b.IsTemporal(t => t.HasPeriodStart(TemporalColumns.From).HasPeriodEnd(TemporalColumns.To));
        });
    }
}
