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

    /// <summary>
    /// Filters this context by the given caller's unit. A Wolverine handler runs in a scope of its own, where the
    /// request's <see cref="UnitScope"/> is not resolved, so a cross-module query carries the caller's unit and a
    /// handler applies it here before reading scoped entities.
    /// </summary>
    public void ViewAs(long unitId, LTree unitPath) => unitScope.Set(unitId, unitPath);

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
