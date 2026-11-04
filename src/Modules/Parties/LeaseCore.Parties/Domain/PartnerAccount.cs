using LeaseCore.Infrastructure.Auditing;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Parties.Domain;

/// <summary>
/// ORG-8, design A3: the account of an external partner is linked to the partner's party (an organization, a sole
/// proprietor or an individual) and to who signs in with it: an employee of the partner organization
/// (<see cref="OrgEmployeeId"/>) or the partner itself. The partner sees what it takes part in.
/// </summary>
public sealed class PartnerAccount : IAuditedPart
{
    private PartnerAccount()
    {
    }

    /// <summary>The Keycloak account (<c>sub</c>).</summary>
    public string Subject { get; private set; } = null!;

    public long PartyId { get; private set; }

    /// <summary>The partner's employee who signs in; <c>null</c> when the partner itself does.</summary>
    public long? OrgEmployeeId { get; private set; }

    public DateTimeOffset LinkedAt { get; private set; }

    public string? LinkedBy { get; private set; }

    public string? LinkedByName { get; private set; }

    // The partner's history shows who signs in for it.
    Type IAuditedPart.AuditRootType => typeof(Party);

    long IAuditedPart.AuditRootId => PartyId;

    public static PartnerAccount Link(string subject, Party partner, OrgEmployee? employee, string? by, string? byName, DateTimeOffset now)
    {
        var account = new PartnerAccount { Subject = subject };
        account.Relink(partner, employee, by, byName, now);
        return account;
    }

    public void Relink(Party partner, OrgEmployee? employee, string? by, string? byName, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(partner);
        if (!partner.HasRole(PartyRoleKind.Partner))
        {
            throw new DomainException($"«{partner.DisplayName}» не партнёр: партнёрскую учётную запись связывают с поставщиком или агентом.");
        }

        if (employee is not null && employee.OrganizationId != partner.Id)
        {
            throw new DomainException("Этот человек не работает у выбранного партнёра.");
        }

        if (employee is null && partner.Kind == PartyKind.Organization)
        {
            throw new DomainException("Под учётной записью организации входит её сотрудник: выберите его.");
        }

        PartyId = partner.Id;
        OrgEmployeeId = employee?.Id;
        LinkedAt = now;
        LinkedBy = by;
        LinkedByName = byName;
    }
}
