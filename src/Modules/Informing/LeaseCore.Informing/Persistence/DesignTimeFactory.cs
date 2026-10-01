using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Scoping;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace LeaseCore.Informing.Persistence;

/// <summary>Lets <c>dotnet ef migrations add</c> build the model without the web host.</summary>
internal sealed class DesignTimeFactory : IDesignTimeDbContextFactory<InformingDbContext>
{
    public InformingDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<InformingDbContext>();
        ModuleDbContextRegistration.Configure(options, "Host=localhost;Database=leasecore", InformingModule.Schema);
        return new InformingDbContext(options.Options, new UnitScope());
    }
}
