using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Parties.Domain;

/// <summary>
/// The first administrator of a company the platform prepared (docs/platform.md): their Keycloak account exists and is
/// invited, but the employee card waits for them. At the first sign-in they fill in their birth date and identity
/// document themselves (the platform keeps no personal data), and become an employee of the head office.
/// </summary>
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

    public static PendingAdministrator Invite(
        string accountSubject, string email, string lastName, string firstName, string? middleName, string? personnelNumber, DateTimeOffset at)
    {
        if (string.IsNullOrWhiteSpace(accountSubject) || string.IsNullOrWhiteSpace(email)
            || string.IsNullOrWhiteSpace(lastName) || string.IsNullOrWhiteSpace(firstName))
        {
            throw new DomainException("У администратора компании должны быть учётная запись, почта, фамилия и имя.");
        }

        return new PendingAdministrator
        {
            AccountSubject = accountSubject,
            Email = email.Trim(),
            LastName = lastName.Trim(),
            FirstName = firstName.Trim(),
            MiddleName = string.IsNullOrWhiteSpace(middleName) ? null : middleName.Trim(),
            PersonnelNumber = string.IsNullOrWhiteSpace(personnelNumber) ? "000001" : personnelNumber.Trim(),
            InvitedAt = at,
        };
    }
}
