using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Egr;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Parties.Endpoints;

/// <summary>Design P7: «Заполнить из ЕГР» — the name, registration, address and activity by the UNP.</summary>
[Tags("Parties")]
public static class EgrEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/parties/egr/{unp}")]
    [Authorize(Policy = Policies.PartyOriginate)]
    public static async Task<Results<Ok<EgrRecord>, NotFound>> Find(string unp, IEgrRegistry registry, CancellationToken ct)
    {
        var normalized = unp.Trim().ToUpperInvariant();
        if (!Unp.IsValid(normalized))
        {
            throw new DomainException("УНП: 9 цифр или латинских заглавных букв.");
        }

        try
        {
            return await registry.FindAsync(normalized, ct) is { } found ? TypedResults.Ok(found) : TypedResults.NotFound();
        }
        catch (EgrUnavailableException e)
        {
            throw new DomainException(e.Message);
        }
    }
}
