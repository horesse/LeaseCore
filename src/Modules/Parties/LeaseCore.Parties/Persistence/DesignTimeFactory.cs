using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Scoping;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace LeaseCore.Parties.Persistence;

/// <summary>For <c>dotnet ef migrations add</c>; no database connection is made.</summary>
internal sealed class DesignTimeFactory : IDesignTimeDbContextFactory<PartiesDbContext>
{
    public PartiesDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<PartiesDbContext>();
        ModuleDbContextRegistration.Configure(options, "Host=localhost;Database=leasecore", PartiesModule.Schema);
        return new PartiesDbContext(options.Options, new UnitScope());
    }
}
