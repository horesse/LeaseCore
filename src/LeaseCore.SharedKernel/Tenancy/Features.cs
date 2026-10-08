namespace LeaseCore.SharedKernel.Tenancy;

/// <summary>
/// The paid functions a company's plan switches on (docs/multitenancy.md). The core of LeaseCore (deals, contracts,
/// schedules, payments, parties, products, reference data, printing, roles, audit, search) is in every plan and has no
/// flag. Turning a function off hides it and closes its writes; its data stays where it is.
/// </summary>
public static class Features
{
    /// <summary>Org structure: creating and moving units. Without it the company works in the units it has.</summary>
    public const string OrgStructure = "org-structure";

    /// <summary>Informing: letters to clients on contract events, their subscriptions and templates.</summary>
    public const string Informing = "informing";

    public const string ClientPortal = "client-portal";
    public const string PartnerPortal = "partner-portal";
    public const string OpenApi = "open-api";
    public const string Branding = "branding";
    public const string Analytics = "analytics";
    public const string Sso = "sso";
    public const string DedicatedCluster = "dedicated-cluster";

    /// <summary>Every function there is: a plan's list and <see cref="RequiresFeatureAttribute"/> name only these.</summary>
    public static IReadOnlyList<string> All { get; } =
        [OrgStructure, Informing, ClientPortal, PartnerPortal, OpenApi, Branding, Analytics, Sso, DedicatedCluster];
}

/// <summary>
/// The endpoint (or every endpoint of the class) belongs to a paid function: a company whose plan lacks it gets
/// 403 <c>FEATURE_NOT_IN_PLAN</c>. Checked by an architecture test against <see cref="Features.All"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, Inherited = false)]
public sealed class RequiresFeatureAttribute(string feature) : Attribute
{
    public string Feature { get; } = feature;
}
