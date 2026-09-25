namespace LeaseCore.SharedKernel.Security;

/// <summary>Realm roles issued by Keycloak in the <c>roles</c> claim (CMN-1).</summary>
public static class Roles
{
    public const string ReferenceAdmin = "reference-admin";
    public const string ProductOwner = "product-owner";
    public const string DealManager = "deal-manager";
    public const string ComplianceOfficer = "compliance-officer";
    public const string Accountant = "accountant";
    public const string Partner = "partner";

    /// <summary>Permission to read unmasked sensitive data (ORG-9).</summary>
    public const string PiiRead = "pii.read";

    public static readonly string[] Staff = [ReferenceAdmin, ProductOwner, DealManager, ComplianceOfficer, Accountant];
}
