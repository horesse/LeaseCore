using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LeaseCore.Infrastructure.Scoping;

public static class UnitScopeMiddleware
{
    /// <summary>Resolves <see cref="UnitScope"/> for an authenticated caller. Must run after authentication.</summary>
    public static IApplicationBuilder UseUnitScope(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        var subject = context.User.FindFirst("sub")?.Value;
        if (subject is not null)
        {
            var directory = context.RequestServices.GetRequiredService<IUserUnitDirectory>();
            if (await directory.FindAsync(subject, context.RequestAborted) is { } unit)
            {
                context.RequestServices.GetRequiredService<UnitScope>().Set(unit.UnitId, new LTree(unit.Path));
            }
        }

        await next(context);
    });
}
