namespace LeaseCore.SharedKernel.Security;

/// <summary>Authorization policy names. Every endpoint must require one of them.</summary>
public static class Policies
{
    public const string Authenticated = nameof(Authenticated);
    public const string Staff = nameof(Staff);
    public const string ReferenceAdmin = nameof(ReferenceAdmin);
    public const string ProductOwner = nameof(ProductOwner);
    public const string DealManager = nameof(DealManager);
    public const string Compliance = nameof(Compliance);
    public const string Accountant = nameof(Accountant);
    public const string PiiRead = nameof(PiiRead);
}
