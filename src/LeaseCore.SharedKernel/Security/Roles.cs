namespace LeaseCore.SharedKernel.Security;

/// <summary>
/// Realm roles issued by Keycloak in the <c>roles</c> claim (CMN-1). Keycloak says who signs in; what an employee may do
/// is the roles of the constructor and their assignments (<see cref="Permissions"/>). The only realm role left marks the
/// account of an external partner (ORG-8).
/// </summary>
public static class Roles
{
    public const string Partner = "partner";
}
