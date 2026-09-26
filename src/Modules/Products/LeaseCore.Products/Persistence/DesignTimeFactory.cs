using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Scoping;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace LeaseCore.Products.Persistence;

/// <summary>Lets <c>dotnet ef migrations add</c> build the model without the web host.</summary>
internal sealed class DesignTimeFactory : IDesignTimeDbContextFactory<ProductsDbContext>
{
    public ProductsDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<ProductsDbContext>();
        ModuleDbContextRegistration.Configure(options, "Host=localhost;Database=leasecore", ProductsModule.Schema);
        return new ProductsDbContext(options.Options, new UnitScope());
    }
}
