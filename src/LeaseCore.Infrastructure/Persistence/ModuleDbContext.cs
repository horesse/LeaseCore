using System.Linq.Expressions;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.SharedKernel.Scoping;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Infrastructure.Persistence;

/// <summary>
/// Base for module DbContexts: sets the module schema and puts the visibility filter
/// <c>@userPaths @&gt; owner_unit_path</c> (the record is at or below one of the roots the caller sees) on every
/// <see cref="IUnitScoped"/> entity (ORG-4, ORG-5, ORG-18), widened with
/// <c>OR @partnerId = ANY(partner_ids)</c> on <see cref="IPartnerVisible"/> ones (ORG-8).
/// Bypassing it requires <c>IgnoreQueryFilters</c> inside a <c>[SystemHandler]</c>.
/// </summary>
public abstract class ModuleDbContext(DbContextOptions options, UnitScope unitScope, string schema) : DbContext(options)
{
    public const string VisibilityFilter = "UnitVisibility";

    /// <summary>Read by the query filter on every query, so it follows the request's <see cref="UnitScope"/>.</summary>
    public LTree[] CurrentUnitPaths => [.. unitScope.Paths];

    /// <summary>ORG-8: the partner's party id, 0 for an employee (no party has it).</summary>
    public long CurrentPartnerId => unitScope.PartnerId ?? 0;

    public string Schema { get; } = schema;

    /// <summary>
    /// Filters this context by the given caller's unit. A Wolverine handler runs in a scope of its own, where the
    /// request's <see cref="UnitScope"/> is not resolved, so a cross-module query carries the caller's unit and a
    /// handler applies it here before reading scoped entities.
    /// </summary>
    public void ViewAs(Viewer viewer) => unitScope.Set(viewer);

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
        var userPaths = Expression.Property(Expression.Constant(this), nameof(CurrentUnitPaths));

        // userPaths.Any(p => p.IsAncestorOf(owner)): Npgsql translates it to the ltree operator `ltree[] @> ltree`.
        var root = Expression.Parameter(typeof(LTree), "p");
        var isAncestor = Expression.Lambda<Func<LTree, bool>>(
            Expression.Call(root, typeof(LTree).GetMethod(nameof(LTree.IsAncestorOf), [typeof(LTree)])!, ownerPath),
            root);
        Expression visible = Expression.Call(typeof(Enumerable), nameof(Enumerable.Any), [typeof(LTree)], userPaths, isAncestor);
        if (typeof(IPartnerVisible).IsAssignableFrom(entityType))
        {
            var partnerIds = Expression.Property(entity, nameof(IPartnerVisible.PartnerIds));
            var partnerId = Expression.Property(Expression.Constant(this), nameof(CurrentPartnerId));
            var contains = Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [typeof(long)], partnerIds, partnerId);
            visible = Expression.OrElse(visible, contains);
        }

        return Expression.Lambda(visible, entity);
    }
}
