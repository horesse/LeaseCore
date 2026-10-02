using System.Globalization;
using LeaseCore.Infrastructure.Scoping;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static LeaseCore.Infrastructure.Authorization.AccessModel;

namespace LeaseCore.Infrastructure.Authorization;

public static class CallerAccessMiddleware
{
    /// <summary>
    /// Asks OpenFGA about an authenticated caller once per request (docs/authorization.md): the company relations
    /// (<see cref="CallerAccess"/>, which the policies read) and, for an employee, the org units they see, which become
    /// the roots of <see cref="UnitScope"/> (ORG-4, ORG-18). A partner is found by the <c>party_id</c> claim and sees by
    /// participation (ORG-8). Must run after authentication and before authorization.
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

            access.Set(subject, await resolver.RelationsAsync(subject, context.User.FindAll("roles").Select(c => c.Value), ct));
            if (access.Has(CompanyRelations.Partner))
            {
                if (long.TryParse(context.User.FindFirst("party_id")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var partyId)
                    && await directory.FindPartnerAsync(partyId, ct) is { } unit)
                {
                    scope.SetPartner(partyId, unit.UnitId, new LTree(unit.Path), unit.IsAgent);
                }
            }
            else if (await directory.FindAsync(subject, ct) is { } home)
            {
                // OpenFGA answers with ids; the paths come from the tree as the records know it (ORG-11 keeps the old
                // ones until the records have moved), and the subtrees of the roots are what the filters compare with.
                var paths = await directory.UnitPathsAsync(ct);
                var visible = (await resolver.UnitsAsync(subject, ct)).Select(id => paths.GetValueOrDefault(id)).OfType<string>();
                scope.Set(home.UnitId, new LTree(home.Path), UnitPaths.Roots(visible).Select(p => new LTree(p)).ToArray());

                // ORG-19: a role held in some units only holds there; under its policy the request changes records of those
                // units, and the actions a response offers (RecordActions) follow the same units.
                foreach (var role in UnitRoles.Values.Where(r => access.Has(r.Somewhere) && !access.Has(r.CompanyWide)))
                {
                    var units = (await resolver.RoleUnitsAsync(subject, role, ct)).Select(id => paths.GetValueOrDefault(id)).OfType<string>();
                    scope.SetRoleRoots(role.Key, UnitPaths.Roots(units).Select(p => new LTree(p)).ToArray());
                }

                if (RoleOfEndpoint(context) is { } endpointRole)
                {
                    scope.RestrictWrites(endpointRole.Key, endpointRole.Label);
                }
            }
        }

        await next(context);
    });

    /// <summary>The unit role behind the endpoint's named policies (<see cref="PolicyUnitRoles"/>), if any.</summary>
    private static UnitRole? RoleOfEndpoint(HttpContext context) =>
        context.GetEndpoint()?.Metadata.GetOrderedMetadata<IAuthorizeData>()
            .Select(a => a.Policy is { } policy ? PolicyUnitRoles.GetValueOrDefault(policy) : null)
            .FirstOrDefault(r => r is not null);
}
