using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Scoping;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace LeaseCore.Origination.Persistence;

/// <summary>Lets <c>dotnet ef migrations add</c> build the model without the web host.</summary>
internal sealed class DesignTimeFactory : IDesignTimeDbContextFactory<OriginationDbContext>
{
    public OriginationDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<OriginationDbContext>();
        ModuleDbContextRegistration.Configure(options, "Host=localhost;Database=leasecore", OriginationModule.Schema);
        return new OriginationDbContext(options.Options, new UnitScope());
    }
}
