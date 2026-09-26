using System.Reflection;
using LeaseCore.Infrastructure.Auditing;
using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Scoping;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.ArchitectureTests;

public sealed class PersistenceTests
{
    private static readonly Type[] DbContextTypes = Solution.Modules
        .SelectMany(m => m.GetTypes())
        .Where(t => t is { IsAbstract: false } && t.IsSubclassOf(typeof(DbContext)))
        .ToArray();

    [Fact]
    public void Each_module_with_a_DbContext_owns_a_distinct_schema()
    {
        var schemas = DbContextTypes.Select(t => (Context: t.Name, Schema: CreateModel(t).GetDefaultSchema())).ToList();

        Assert.NotEmpty(schemas);
        Assert.All(schemas, s => Assert.False(string.IsNullOrEmpty(s.Schema), $"{s.Context} has no default schema."));
        Assert.Equal(schemas.Count, schemas.Select(s => s.Schema).Distinct().Count());
    }

    [Fact]
    public void Entities_with_owner_unit_path_implement_IUnitScoped()
    {
        var violations = DbContextTypes
            .SelectMany(t => CreateModel(t).GetEntityTypes())
            .Where(e => e.FindProperty(nameof(IUnitScoped.OwnerUnitPath)) is not null
                && !typeof(IUnitScoped).IsAssignableFrom(e.ClrType))
            .Select(e => e.ClrType.FullName)
            .ToList();

        Assert.True(violations.Count == 0, $"Must implement IUnitScoped (ORG-5): {string.Join(", ", violations)}");
    }

    [Fact]
    public void Every_module_DbContext_derives_from_ModuleDbContext()
    {
        var violations = DbContextTypes.Where(t => !t.IsSubclassOf(typeof(ModuleDbContext))).Select(t => t.FullName).ToList();

        Assert.True(violations.Count == 0, $"Must derive from ModuleDbContext (visibility filter, ORG-5): {string.Join(", ", violations)}");
    }

    [Fact]
    public void Every_IUnitScoped_entity_has_the_visibility_filter()
    {
        var scoped = DbContextTypes
            .SelectMany(t => CreateModel(t).GetEntityTypes())
            .Where(e => typeof(IUnitScoped).IsAssignableFrom(e.ClrType))
            .ToList();

        Assert.NotEmpty(scoped);
        var violations = scoped
            .Where(e => e.FindDeclaredQueryFilter(ModuleDbContext.VisibilityFilter) is null)
            .Select(e => e.ClrType.FullName)
            .ToList();

        Assert.True(violations.Count == 0, $"No visibility filter (ORG-5): {string.Join(", ", violations)}");
    }

    [Fact]
    public void Records_of_unit_owned_aggregates_name_their_root_for_the_audit()
    {
        // CMN-3: a record that points at a unit-owned aggregate (ContractId, PartyId…) would otherwise land in the journal
        // with no owner unit, visible to every branch.
        var violations = DbContextTypes
            .Select(CreateModel)
            .SelectMany(model =>
            {
                var roots = model.GetEntityTypes().Where(e => typeof(IUnitScoped).IsAssignableFrom(e.ClrType)).Select(e => e.ClrType.Name + "Id").ToHashSet();
                return model.GetEntityTypes().Where(e =>
                    AuditInterceptor.IsAudited(e)
                    && !e.IsOwned()
                    && !typeof(IUnitScoped).IsAssignableFrom(e.ClrType)
                    && !typeof(IAuditedPart).IsAssignableFrom(e.ClrType)
                    && e.GetProperties().Any(p => roots.Contains(p.Name)));
            })
            .Select(e => e.ClrType.FullName)
            .ToList();

        Assert.True(violations.Count == 0, $"Implement IAuditedPart or mark [NotAudited] (CMN-3): {string.Join(", ", violations)}");
    }

    private static Microsoft.EntityFrameworkCore.Metadata.IModel CreateModel(Type contextType)
    {
        var optionsType = typeof(DbContextOptionsBuilder<>).MakeGenericType(contextType);
        var builder = (DbContextOptionsBuilder)Activator.CreateInstance(optionsType)!;
        ModuleDbContextRegistration.Configure(builder, "Host=localhost;Database=model-only", "model_only");

        using var context = (DbContext)Activator.CreateInstance(contextType, builder.Options, new UnitScope())!;
        return context.Model;
    }
}
