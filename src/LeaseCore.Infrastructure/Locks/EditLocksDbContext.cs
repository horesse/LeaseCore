using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Scoping;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace LeaseCore.Infrastructure.Locks;

/// <summary>
/// APP-7, CTR-8: the edit locks of every module, schema <c>locks</c>. A lock names its record (<c>application:42</c>,
/// <c>contract:17</c>), so the modules whose aggregates are event streams (docs/marten.md) take them here, without a
/// DbContext of their own. See <see cref="EditLocks"/>.
/// </summary>
public sealed class EditLocksDbContext(DbContextOptions<EditLocksDbContext> options, UnitScope unitScope)
    : ModuleDbContext(options, unitScope, SchemaName)
{
    public const string SchemaName = "locks";

    protected override void ConfigureModel(ModelBuilder modelBuilder) => modelBuilder.MapEditLocks();
}

public static class EditLocksRegistration
{
    /// <summary>APP-7, CTR-8: the table of edit locks; modules take them through <see cref="EditLocks"/>.</summary>
    public static IHostApplicationBuilder AddEditLocks(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (builder.Services.All(d => d.ServiceType != typeof(EditLocksDbContext)))
        {
            builder.AddModuleDbContext<EditLocksDbContext>(EditLocksDbContext.SchemaName);
            builder.Services.AddSingleton<EditLocks>();
        }

        return builder;
    }
}

/// <summary>Lets <c>dotnet ef migrations add</c> build the model without the web host.</summary>
internal sealed class EditLocksDesignTimeFactory : IDesignTimeDbContextFactory<EditLocksDbContext>
{
    public EditLocksDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<EditLocksDbContext>();
        ModuleDbContextRegistration.Configure(options, "Host=localhost;Database=leasecore", EditLocksDbContext.SchemaName);
        return new EditLocksDbContext(options.Options, new UnitScope());
    }
}
