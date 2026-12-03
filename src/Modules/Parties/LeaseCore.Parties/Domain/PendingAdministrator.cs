using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Parties.Domain;

/// <summary>Legacy invitation record retained in the database model for existing installations.</summary>
public sealed class PendingAdministrator
{
    private PendingAdministrator()
    {
    }

    public long Id { get; private set; }

    /// <summary>The <c>sub</c> of the account the platform's invitation went to.</summary>
    public string AccountSubject { get; private set; } = null!;

    public string Email { get; private set; } = null!;

    public string LastName { get; private set; } = null!;

    public string FirstName { get; private set; } = null!;

    public string? MiddleName { get; private set; }

    public string PersonnelNumber { get; private set; } = null!;

    public DateTimeOffset InvitedAt { get; private set; }
}
