using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Scoping;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace LeaseCore.Reference.Persistence;

/// <summary>For <c>dotnet ef migrations add</c>; no database connection is made.</summary>
internal sealed class DesignTimeFactory : IDesignTimeDbContextFactory<ReferenceDbContext>
{
    public ReferenceDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<ReferenceDbContext>();
        ModuleDbContextRegistration.Configure(options, "Host=localhost;Database=leasecore", ReferenceModule.Schema);
        return new ReferenceDbContext(options.Options, new UnitScope());
    }
}
