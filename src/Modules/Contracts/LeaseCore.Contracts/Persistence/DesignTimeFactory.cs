using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Scoping;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace LeaseCore.Contracts.Persistence;

/// <summary>Lets <c>dotnet ef migrations add</c> build the model without the web host.</summary>
internal sealed class DesignTimeFactory : IDesignTimeDbContextFactory<ContractsDbContext>
{
    public ContractsDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<ContractsDbContext>();
        ModuleDbContextRegistration.Configure(options, "Host=localhost;Database=leasecore", ContractsModule.Schema);
        return new ContractsDbContext(options.Options, new UnitScope());
    }
}
