using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Products.Documents;
using LeaseCore.Products.Domain;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Products.Persistence;

public sealed class ProductsDbContext(DbContextOptions<ProductsDbContext> options, UnitScope unitScope)
    : ModuleDbContext(options, unitScope, ProductsModule.Schema)
{
    public DbSet<Product> Products => Set<Product>();

    public DbSet<ProductVersion> Versions => Set<ProductVersion>();

    /// <summary>DOC-1: print templates with their product, document type and period.</summary>
    public DbSet<DocumentTemplate> DocumentTemplates => Set<DocumentTemplate>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Product>(b =>
        {
            b.Property(p => p.Id).UseIdentityByDefaultColumn();
            b.Property(p => p.Code).HasMaxLength(64);
            b.HasIndex(p => p.Code).IsUnique();
            b.Property(p => p.Name).HasMaxLength(200);
        });

        modelBuilder.Entity<ProductVersion>(b =>
        {
            b.ToTable("product_versions");
            b.Property(v => v.Id).UseIdentityByDefaultColumn();
            b.Property(v => v.Status).HasConversion<string>().HasMaxLength(20);
            b.Property(v => v.Terms).HasJsonbObjectConversion();
            b.Property(v => v.Form).HasJsonbObjectConversion();
            b.Property(v => v.Rules).HasJsonbConversion();
            b.HasIndex(v => new { v.ProductId, v.Number }).IsUnique();

            // PRD-4: at most one draft per product. Non-overlapping periods are an exclusion constraint in the migration.
            b.HasIndex(v => v.ProductId).IsUnique().HasFilter("status = 'Draft'").HasDatabaseName("ix_product_versions_one_draft");
            b.HasOne<Product>().WithMany().HasForeignKey(v => v.ProductId).OnDelete(DeleteBehavior.Restrict);
        });

        // DOC-1: non-overlapping periods per product (or all products) and type are an exclusion constraint in the migration.
        modelBuilder.Entity<DocumentTemplate>(b =>
        {
            b.ToTable("document_templates");
            b.Property(t => t.Id).UseIdentityByDefaultColumn();
            b.Property(t => t.Name).HasMaxLength(200);
            b.Property(t => t.Type).HasConversion<string>().HasMaxLength(30);
            b.Property(t => t.FileName).HasMaxLength(255);
            b.Property(t => t.StorageKey).HasMaxLength(200);
            b.Property(t => t.UploadedBy).HasMaxLength(100);
            b.Property(t => t.UploadedByName).HasMaxLength(200);
            b.HasIndex(t => new { t.Type, t.ProductId });
            b.HasOne<Product>().WithMany().HasForeignKey(t => t.ProductId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
