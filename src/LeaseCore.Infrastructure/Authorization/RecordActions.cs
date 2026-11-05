using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Infrastructure.Tenancy;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace LeaseCore.Infrastructure.Authorization;

/// <summary>
/// ORG-20: the actions a response offers on one record, so the web app shows the buttons the server would accept and
/// no others. An action is offered when the caller passes its endpoint's named policy and, for a permission held in some
/// units only (ORG-19), the record is in one of them; the record's own state (a status, the author for ORG-21) is the
/// caller's part of <see cref="Of{TAction}"/>. The endpoint still checks everything: the list only saves a 403.
/// </summary>
public static class RecordActions
{
    /// <summary>The caller would pass the endpoint of <paramref name="policy"/> on a record of <paramref name="ownerUnitPath"/>.</summary>
    public static bool May(HttpContext http, string policy, string ownerUnitPath)
    {
        ArgumentNullException.ThrowIfNull(http);

        // A suspended company reads only: no write is offered (X3 of the design), whatever the roles.
        if (http.RequestServices.GetService<CurrentTenant>()?.State is { ReadOnly: true })
        {
            return false;
        }

        if (!AccessModel.PolicyRelations.TryGetValue(policy, out var relation) || !CallerAccess.Of(http).Has(relation))
        {
            return false;
        }

        return !AccessModel.PolicyWrites.TryGetValue(policy, out var permission)
            || http.RequestServices.GetService<UnitScope>() is not { } scope
            || scope.CanWrite(permission, ownerUnitPath);
    }

    /// <summary>The allowed ones of <paramref name="candidates"/>, in their order.</summary>
    public static IReadOnlyList<TAction> Of<TAction>(params ReadOnlySpan<(TAction Action, bool Allowed)> candidates)
    {
        var actions = new List<TAction>(candidates.Length);
        foreach (var (action, allowed) in candidates)
        {
            if (allowed)
            {
                actions.Add(action);
            }
        }

        return actions;
    }
}
