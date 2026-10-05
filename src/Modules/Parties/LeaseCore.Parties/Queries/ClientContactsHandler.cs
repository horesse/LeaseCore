using LeaseCore.Parties.Contracts;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Persistence;
using LeaseCore.SharedKernel.Scoping;
using Microsoft.EntityFrameworkCore;
using Wolverine.Attributes;

namespace LeaseCore.Parties.Queries;

/// <summary>Informing: the addresses of clients for letters about their contracts.</summary>
[NonTransactional]
[SystemHandler("Letters to clients go out on events and on a schedule, with no caller; the contract the letter is about decides who sees it.")]
public static class ClientContactsHandler
{
    public static async Task<ClientContacts> Handle(GetClientContacts query, PartiesDbContext db, CancellationToken ct)
    {
        var ids = query.Ids.Distinct().ToList();
        var parties = await db.Parties.IgnoreQueryFilters().AsNoTracking().Where(p => ids.Contains(p.Id)).ToListAsync(ct);
        return new ClientContacts(parties
            .Select(p => new ClientContact(
                p.Id,
                (PartyType)p.Kind,
                p.DisplayName,
                p.Contacts.Where(c => c.Kind == ContactKind.Email).Select(c => c.Value).ToList(),
                p.Person is { } person
                    ? string.Join(' ', new[] { person.FirstName, person.MiddleName }.Where(n => !string.IsNullOrWhiteSpace(n)))
                    : p.Organization?.HeadName))
            .ToList());
    }
}
