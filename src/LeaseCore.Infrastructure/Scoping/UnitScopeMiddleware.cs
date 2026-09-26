using System.Globalization;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LeaseCore.Infrastructure.Scoping;

public static class UnitScopeMiddleware
{
    /// <summary>
    /// Resolves <see cref="UnitScope"/> for an authenticated caller: an employee by <c>sub</c> (ORG-5), a partner by the
    /// <c>party_id</c> claim (ORG-8). Must run after authentication.
    /// </summary>
    public static IApplicationBuilder UseUnitScope(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        var subject = context.User.FindFirst("sub")?.Value;
        if (subject is not null)
        {
            var directory = context.RequestServices.GetRequiredService<IUserUnitDirectory>();
            var scope = context.RequestServices.GetRequiredService<UnitScope>();
            if (context.User.IsInRole(Roles.Partner))
            {
                if (long.TryParse(context.User.FindFirst("party_id")?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var partyId)
                    && await directory.FindPartnerAsync(partyId, context.RequestAborted) is { } unit)
                {
                    scope.SetPartner(partyId, unit.UnitId, new LTree(unit.Path), unit.IsAgent);
                }
            }
            else if (await directory.FindAsync(subject, context.RequestAborted) is { } unit)
            {
                scope.Set(unit.UnitId, new LTree(unit.Path));
            }
        }

        await next(context);
    });
}
