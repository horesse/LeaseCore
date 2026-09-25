using System.Linq.Expressions;
using LeaseCore.Infrastructure.Scoping;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Infrastructure.Persistence;

/// <summary>
/// Base for module DbContexts: sets the module schema and puts the visibility filter
/// <c>owner_unit_path &lt;@ @userPath</c> on every <see cref="IUnitScoped"/> entity (ORG-4, ORG-5).
/// Bypassing it requires <c>IgnoreQueryFilters</c> inside a <c>[SystemHandler]</c>.
/// </summary>
public abstract class ModuleDbContext(DbContextOptions options, UnitScope unitScope, string schema) : DbContext(options)
{
    public const string VisibilityFilter = "UnitVisibility";

    /// <summary>Read by the query filter on every query, so it follows the request's <see cref="UnitScope"/>.</summary>
    public LTree CurrentUnitPath => unitScope.Path;

    public string Schema { get; } = schema;

    protected abstract void ConfigureModel(ModelBuilder modelBuilder);

    protected sealed override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        ConfigureModel(modelBuilder);

        foreach (var entityType in modelBuilder.Model.GetEntityTypes()
                     .Where(e => e.BaseType is null && typeof(IUnitScoped).IsAssignableFrom(e.ClrType)))
        {
            modelBuilder.Entity(entityType.ClrType).HasQueryFilter(VisibilityFilter, BuildVisibilityFilter(entityType.ClrType));
        }
    }

    private LambdaExpression BuildVisibilityFilter(Type entityType)
    {
        var entity = Expression.Parameter(entityType, "e");
        var ownerPath = Expression.Property(entity, nameof(IUnitScoped.OwnerUnitPath));
        var userPath = Expression.Property(Expression.Constant(this), nameof(CurrentUnitPath));
        var isDescendant = Expression.Call(ownerPath, typeof(LTree).GetMethod(nameof(LTree.IsDescendantOf), [typeof(LTree)])!, userPath);
        return Expression.Lambda(isDescendant, entity);
    }
}
