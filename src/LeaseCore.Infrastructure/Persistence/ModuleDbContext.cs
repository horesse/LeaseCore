using System.Linq.Expressions;
using System.Reflection;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.SharedKernel.Scoping;
using LeaseCore.SharedKernel.Security;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Infrastructure.Persistence;

/// <summary>
/// Base for module DbContexts: sets the module schema and puts the visibility filter
/// <c>@roots @&gt; owner_unit_path OR owner_unit_path = ANY(@exact)</c> (the record is at or below a unit the caller
/// reads, or in a unit they read without its subtree) on every <see cref="IUnitScoped"/> entity (ORG-4, ORG-5, ORG-18);
/// the units are those of the entity's reading permission (<see cref="VisibleWithAttribute"/>), or of any one. Widened with
/// <c>OR @partnerId = ANY(partner_ids)</c> on <see cref="IPartnerVisible"/> ones (ORG-8).
/// Bypassing it requires <c>IgnoreQueryFilters</c> inside a <c>[SystemHandler]</c>. Saving checks that the request may
/// change the unit-owned records it touches (ORG-19).
/// </summary>
public abstract class ModuleDbContext(DbContextOptions options, UnitScope unitScope, string schema) : DbContext(options)
{
    public const string VisibilityFilter = "UnitVisibility";

    // Read by the query filters on every query, so they follow the request's UnitScope.
    public LTree[] VisibleRoots => Roots(unitScope.Visible);

    public LTree[] VisibleExact => Exact(unitScope.Visible);

    public LTree[] PartyRoots => Roots(unitScope.UnitsOf(Permissions.PartyRead));

    public LTree[] PartyExact => Exact(unitScope.UnitsOf(Permissions.PartyRead));

    public LTree[] ApplicationRoots => Roots(unitScope.UnitsOf(Permissions.ApplicationRead));

    public LTree[] ApplicationExact => Exact(unitScope.UnitsOf(Permissions.ApplicationRead));

    public LTree[] ContractRoots => Roots(unitScope.UnitsOf(Permissions.ContractRead));

    public LTree[] ContractExact => Exact(unitScope.UnitsOf(Permissions.ContractRead));

    public LTree[] PaymentRoots => Roots(unitScope.UnitsOf(Permissions.PaymentRead));

    public LTree[] PaymentExact => Exact(unitScope.UnitsOf(Permissions.PaymentRead));

    /// <summary>ORG-8: the partner's party id, 0 for an employee (no party has it).</summary>
    public long CurrentPartnerId => unitScope.PartnerId ?? 0;

    public string Schema { get; } = schema;

    /// <summary>
    /// Filters this context by the given caller's unit. A Wolverine handler runs in a scope of its own, where the
    /// request's <see cref="UnitScope"/> is not resolved, so a cross-module query carries the caller's unit and a
    /// handler applies it here before reading scoped entities.
    /// </summary>
    public void ViewAs(Viewer viewer) => unitScope.Set(viewer);

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        EnsureWritable();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        EnsureWritable();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected abstract void ConfigureModel(ModelBuilder modelBuilder);

    /// <summary>
    /// ORG-19: under a permission held in some units only, every unit-owned record the request adds, changes or deletes
    /// must belong to one of them, before and after the change. One place for every endpoint of the permission.
    /// </summary>
    private void EnsureWritable()
    {
        if (unitScope.WritablePaths is null)
        {
            return;
        }

        if (ChangeTracker.AutoDetectChangesEnabled)
        {
            ChangeTracker.DetectChanges();
        }

        foreach (var entry in ChangeTracker.Entries<IUnitScoped>())
        {
            if (entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            {
                unitScope.EnsureWritable(entry.Entity.OwnerUnitPath.ToString());
                if (entry.State is EntityState.Modified
                    && entry.Property(nameof(IUnitScoped.OwnerUnitPath)).OriginalValue is LTree original)
                {
                    unitScope.EnsureWritable(original.ToString());
                }
            }
        }
    }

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

    private static LTree[] Roots(UnitSet units) => [.. units.Roots.Select(p => new LTree(p))];

    private static LTree[] Exact(UnitSet units) => [.. units.Exact.Select(e => new LTree(e.Path))];

    /// <summary>The properties with the roots and the exact units of the entity's reading permission.</summary>
    private static (string Roots, string Exact) UnitsOf(Type entityType) =>
        entityType.GetCustomAttribute<VisibleWithAttribute>()?.ReadPermission switch
        {
            null => (nameof(VisibleRoots), nameof(VisibleExact)),
            Permissions.PartyRead => (nameof(PartyRoots), nameof(PartyExact)),
            Permissions.ApplicationRead => (nameof(ApplicationRoots), nameof(ApplicationExact)),
            Permissions.ContractRead => (nameof(ContractRoots), nameof(ContractExact)),
            Permissions.PaymentRead => (nameof(PaymentRoots), nameof(PaymentExact)),
            var other => throw new InvalidOperationException($"{entityType.Name}: {other} is not a reading permission."),
        };

    private LambdaExpression BuildVisibilityFilter(Type entityType)
    {
        var entity = Expression.Parameter(entityType, "e");
        var ownerPath = Expression.Property(entity, nameof(IUnitScoped.OwnerUnitPath));
        var (rootsProperty, exactProperty) = UnitsOf(entityType);
        var roots = Expression.Property(Expression.Constant(this), rootsProperty);
        var exact = Expression.Property(Expression.Constant(this), exactProperty);

        // roots.Any(p => p.IsAncestorOf(owner)): Npgsql translates it to the ltree operator `ltree[] @> ltree`; exact.Contains(owner) to `= ANY`.
        var root = Expression.Parameter(typeof(LTree), "p");
        var isAncestor = Expression.Lambda<Func<LTree, bool>>(
            Expression.Call(root, typeof(LTree).GetMethod(nameof(LTree.IsAncestorOf), [typeof(LTree)])!, ownerPath),
            root);
        Expression visible = Expression.OrElse(
            Expression.Call(typeof(Enumerable), nameof(Enumerable.Any), [typeof(LTree)], roots, isAncestor),
            Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [typeof(LTree)], exact, ownerPath));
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
