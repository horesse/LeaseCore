using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Products.Domain;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Products.Persistence;

public sealed class ProductsDbContext(DbContextOptions<ProductsDbContext> options, UnitScope unitScope)
    : ModuleDbContext(options, unitScope, ProductsModule.Schema)
{
    public DbSet<Product> Products => Set<Product>();

    public DbSet<ProductVersion> Versions => Set<ProductVersion>();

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
    }
}
