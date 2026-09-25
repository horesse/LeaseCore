using System.Reflection;
using LeaseCore.SharedKernel.Scoping;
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

    private static Microsoft.EntityFrameworkCore.Metadata.IModel CreateModel(Type contextType)
    {
        var optionsType = typeof(DbContextOptionsBuilder<>).MakeGenericType(contextType);
        var builder = (DbContextOptionsBuilder)Activator.CreateInstance(optionsType)!;
        builder.UseNpgsql("Host=localhost;Database=model-only");

        using var context = (DbContext)Activator.CreateInstance(contextType, builder.Options)!;
        return context.Model;
    }
}
