using System.Text.Json;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Catalog.Domain;
using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Scoping;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Catalog.Persistence;

public sealed class CatalogDbContext(DbContextOptions<CatalogDbContext> options, UnitScope unitScope)
    : ModuleDbContext(options, unitScope, CatalogModule.Schema)
{
    public DbSet<CharacteristicDefinition> Characteristics => Set<CharacteristicDefinition>();

    public DbSet<AssetType> AssetTypes => Set<AssetType>();

    public DbSet<AssetSchemaVersion> SchemaVersions => Set<AssetSchemaVersion>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CharacteristicDefinition>(b =>
        {
            b.ToTable("characteristics");
            b.Property(c => c.Id).UseIdentityByDefaultColumn();
            b.Property(c => c.Code).HasMaxLength(64);
            b.HasIndex(c => c.Code).IsUnique();
            b.Property(c => c.Name).HasMaxLength(200);
            b.Property(c => c.Type).HasConversion<string>().HasMaxLength(20);
            b.Property(c => c.DictionaryCode).HasMaxLength(64);
            b.Property(c => c.Unit).HasMaxLength(40);
            b.Property(c => c.Hint).HasMaxLength(1000);
            b.ComplexProperty(c => c.Rules, r =>
            {
                r.Property(x => x.Pattern).HasMaxLength(500);
                r.Property(x => x.Min).HasPrecision(28, 10);
                r.Property(x => x.Max).HasPrecision(28, 10);
            });
        });

        modelBuilder.Entity<AssetType>(b =>
        {
            b.Property(t => t.Id).UseIdentityByDefaultColumn();
            b.Property(t => t.Code).HasMaxLength(64);
            b.HasIndex(t => t.Code).IsUnique();
            b.Property(t => t.Name).HasMaxLength(200);
            b.HasOne<AssetType>().WithMany().HasForeignKey(t => t.ParentId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AssetSchemaVersion>(b =>
        {
            b.ToTable("asset_schema_versions");
            b.Property(v => v.Id).UseIdentityByDefaultColumn();
            b.Property(v => v.Status).HasConversion<string>().HasMaxLength(20);
            b.Property(v => v.Items).HasJsonbConversion();
            b.Property(v => v.Operations).HasColumnType("jsonb").HasConversion(
                value => JsonSerializer.Serialize(value, JsonSerializerOptions.Default),
                value => JsonSerializer.Deserialize<AssetOperationsConfiguration>(value, JsonSerializerOptions.Default));
            b.HasIndex(v => new { v.AssetTypeId, v.Number }).IsUnique();

            // CHR-3: at most one draft per asset type.
            b.HasIndex(v => v.AssetTypeId).IsUnique().HasFilter("status = 'Draft'").HasDatabaseName("ix_asset_schema_versions_one_draft");
            b.HasOne<AssetType>().WithMany().HasForeignKey(v => v.AssetTypeId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
