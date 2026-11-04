using LeaseCore.Infrastructure.Auditing;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.SharedKernel.Scoping;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LeaseCore.Infrastructure.Authorization;

public static class CallerAccessMiddleware
{
    /// <summary>
    /// Asks OpenFGA about an authenticated caller once per request (docs/authorization.md): the relations of their account
    /// (<see cref="CallerAccess"/>, which the policies read) and, for an employee, the units where they hold each unit
    /// permission, which become <see cref="UnitScope"/> (ORG-4, ORG-19). A partner is found by the link of its account
    /// and sees by participation (ORG-8). Must run after authentication and before authorization.
    /// </summary>
    public static IApplicationBuilder UseCallerAccess(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        var subject = context.User.FindFirst("sub")?.Value;
        if (subject is not null)
        {
            var services = context.RequestServices;
            var resolver = services.GetRequiredService<AccessResolver>();
            var access = services.GetRequiredService<CallerAccess>();
            var directory = services.GetRequiredService<IUserUnitDirectory>();
            var scope = services.GetRequiredService<UnitScope>();
            var ct = context.RequestAborted;
            await SignIns.TrackAsync(context, subject, ct);

            access.Set(subject, await resolver.RelationsAsync(subject, context.User.FindAll("roles").Select(c => c.Value), ct));
            if (access.Has(AccessModel.AccountRelations.Partner) && !access.Has(AccessModel.AccountRelations.Staff))
            {
                if (await directory.FindPartnerAsync(subject, ct) is { } partner)
                {
                    scope.SetPartner(partner.PartyId, partner.UnitId, new LTree(partner.Path), partner.IsAgent);
                }
            }
            else if (await directory.FindAsync(subject, ct) is { } home)
            {
                // OpenFGA answers with ids; the paths come from the tree as the records know it (ORG-11 keeps the old
                // ones until the records have moved).
                var paths = await directory.UnitPathsAsync(ct);
                var tree = paths.Values.ToArray();
                var units = new Dictionary<string, UnitSet>(StringComparer.Ordinal);
                var visible = new HashSet<string>(StringComparer.Ordinal);
                foreach (var permission in AccessModel.UnitPermissions.Where(access.Holds))
                {
                    var held = access.HoldsEverywhere(permission)
                        ? tree
                        : (await resolver.UnitsAsync(subject, permission, ct)).Select(id => paths.GetValueOrDefault(id)).OfType<string>().ToArray();
                    units[permission] = UnitSet.Cover(held, tree);
                    if (Permissions.Reads.Contains(permission))
                    {
                        visible.UnionWith(held);
                    }
                }

                scope.Set(home.UnitId, new LTree(home.Path), units, UnitSet.Cover(visible, tree), AccessModel.UnitPermissions.Where(access.HoldsEverywhere));

                // ORG-19: under the endpoint's permission the request changes records of the units where it is held.
                if (PermissionOfEndpoint(context) is { } written)
                {
                    scope.RestrictWrites(written);
                }
            }
        }

        await next(context);
    });

    /// <summary>The unit permission behind the endpoint's named policies that changes records (<see cref="AccessModel.PolicyWrites"/>), if any.</summary>
    private static string? PermissionOfEndpoint(HttpContext context) =>
        context.GetEndpoint()?.Metadata.GetOrderedMetadata<IAuthorizeData>()
            .Select(a => a.Policy is { } policy ? AccessModel.PolicyWrites.GetValueOrDefault(policy) : null)
            .FirstOrDefault(p => p is not null);
}
