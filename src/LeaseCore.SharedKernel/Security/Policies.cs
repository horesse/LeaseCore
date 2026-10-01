namespace LeaseCore.SharedKernel.Security;

/// <summary>Authorization policy names. Every endpoint must require one of them.</summary>
public static class Policies
{
    public const string Authenticated = nameof(Authenticated);
    public const string Staff = nameof(Staff);

    /// <summary>ORG-8: staff or a partner. Visibility filters decide what a partner sees behind such an endpoint.</summary>
    public const string Workspace = nameof(Workspace);

    /// <summary>ORG-8: a deal manager or a partner (an agent creates applications and clients; checked by the endpoint).</summary>
    public const string Origination = nameof(Origination);
    public const string ReferenceAdmin = nameof(ReferenceAdmin);
    public const string ProductOwner = nameof(ProductOwner);
    public const string DealManager = nameof(DealManager);
    public const string Compliance = nameof(Compliance);
    public const string Accountant = nameof(Accountant);
    public const string PiiRead = nameof(PiiRead);

    /// <summary>Informing: keeps the subscriptions, templates and settings of letters to clients (a reference administrator or a product owner).</summary>
    public const string Informing = nameof(Informing);
}
