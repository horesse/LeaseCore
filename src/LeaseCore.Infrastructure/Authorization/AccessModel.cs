using System.Globalization;
using LeaseCore.SharedKernel.Security;

namespace LeaseCore.Infrastructure.Authorization;

/// <summary>
/// The names of the authorization model in OpenFGA (deploy/openfga/leasecore.fga, docs/authorization.md): object types,
/// relations, the one company object and how a Keycloak realm role becomes a relation of the company.
/// </summary>
public static class AccessModel
{
    /// <summary>The leasing company: every company-wide permission is a relation of this object.</summary>
    public const string Company = "company:leasecore";

    /// <summary>The condition of a grant that ends (ORG-18): the tuple carries <c>expires_at</c>, a check passes <c>current_time</c>.</summary>
    public const string GrantCondition = "active_grant";

    public const string UnitType = "org_unit";

    /// <summary>Relations of <c>company</c>: the employee, the roles and what the API's named policies ask.</summary>
    public static class CompanyRelations
    {
        public const string Employee = "employee";
        public const string ReferenceAdmin = "reference_admin";
        public const string ProductOwner = "product_owner";
        public const string DealManager = "deal_manager";
        public const string ComplianceOfficer = "compliance_officer";
        public const string Accountant = "accountant";
        public const string CompanyDealManager = "company_deal_manager";
        public const string CompanyComplianceOfficer = "company_compliance_officer";
        public const string CompanyAccountant = "company_accountant";
        public const string UnitDealManager = "unit_deal_manager";
        public const string UnitComplianceOfficer = "unit_compliance_officer";
        public const string UnitAccountant = "unit_accountant";
        public const string UnitHead = "unit_head";
        public const string PiiReader = "pii_reader";
        public const string Partner = "partner";
        public const string Staff = "staff";
        public const string Workspace = "workspace";
        public const string Originator = "originator";
        public const string Informing = "informing";
    }

    /// <summary>Relations of <c>org_unit</c>.</summary>
    public static class UnitRelations
    {
        public const string Company = "company";
        public const string Parent = "parent";
        public const string Member = "member";
        public const string Delegate = "delegate";
        public const string Viewer = "viewer";
        public const string AssignedDealManager = "assigned_deal_manager";
        public const string AssignedComplianceOfficer = "assigned_compliance_officer";
        public const string AssignedAccountant = "assigned_accountant";
        public const string DealManager = "deal_manager";
        public const string ComplianceOfficer = "compliance_officer";
        public const string Accountant = "accountant";
        public const string AssignedHead = "assigned_head";
        public const string ApproveAccess = "approve_access";
    }

    /// <summary>
    /// ORG-19: a role that may be held in a unit and below it instead of the whole company. <paramref name="Key"/> is the
    /// realm role of the same meaning; <paramref name="CompanyWide"/> is that realm role in the company,
    /// <paramref name="Somewhere"/> marks a holder in some unit, <paramref name="Assigned"/> is the tuple on the unit and
    /// <paramref name="OnUnit"/> asks whether the role holds for the unit's records, whichever way it is held.
    /// </summary>
    public sealed record UnitRole(string Key, string Label, string CompanyWide, string Somewhere, string Assigned, string OnUnit);

    public static readonly UnitRole DealManagerRole = new(
        Roles.DealManager, "менеджер по сделкам", CompanyRelations.CompanyDealManager, CompanyRelations.UnitDealManager,
        UnitRelations.AssignedDealManager, UnitRelations.DealManager);

    public static readonly UnitRole ComplianceOfficerRole = new(
        Roles.ComplianceOfficer, "комплаенс-офицер", CompanyRelations.CompanyComplianceOfficer, CompanyRelations.UnitComplianceOfficer,
        UnitRelations.AssignedComplianceOfficer, UnitRelations.ComplianceOfficer);

    public static readonly UnitRole AccountantRole = new(
        Roles.Accountant, "бухгалтер", CompanyRelations.CompanyAccountant, CompanyRelations.UnitAccountant,
        UnitRelations.AssignedAccountant, UnitRelations.Accountant);

    /// <summary>
    /// ORG-22: the head of a unit and everything below it, who approves requests for access to it. No realm role means
    /// it: in the whole company the reference-data administrator approves.
    /// </summary>
    public static readonly UnitRole HeadRole = new(
        HeadKey, "руководитель подразделения", CompanyRelations.ReferenceAdmin, CompanyRelations.UnitHead, UnitRelations.AssignedHead,
        UnitRelations.ApproveAccess);

    /// <summary>ORG-22: the head of a unit as the web app knows the role (<c>/api/me</c>); not a realm role.</summary>
    public const string HeadKey = "unit-head";

    /// <summary>ORG-19: the roles that may be held in a unit and limit what the request changes, by <see cref="UnitRole.Key"/>.</summary>
    public static readonly IReadOnlyDictionary<string, UnitRole> UnitRoles = new[] { DealManagerRole, ComplianceOfficerRole, AccountantRole }
        .ToDictionary(r => r.Key, StringComparer.Ordinal);

    /// <summary>
    /// ORG-19: the named policies whose endpoints change records of a unit under a role that may be held in a unit only;
    /// such a request changes only records of the units where the caller holds it (<c>UnitScope.EnsureWritable</c>).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, UnitRole> PolicyUnitRoles = new Dictionary<string, UnitRole>(StringComparer.Ordinal)
    {
        [Policies.DealManager] = DealManagerRole,
        [Policies.Origination] = DealManagerRole,
        [Policies.Compliance] = ComplianceOfficerRole,
        [Policies.Accountant] = AccountantRole,
    };

    /// <summary>A Keycloak realm role and the company relation it means; the token's roles come to every check as contextual tuples.</summary>
    public static readonly IReadOnlyDictionary<string, string> RoleRelations = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [Roles.ReferenceAdmin] = CompanyRelations.ReferenceAdmin,
        [Roles.ProductOwner] = CompanyRelations.ProductOwner,
        [Roles.DealManager] = CompanyRelations.CompanyDealManager,
        [Roles.ComplianceOfficer] = CompanyRelations.CompanyComplianceOfficer,
        [Roles.Accountant] = CompanyRelations.CompanyAccountant,
        [Roles.PiiRead] = CompanyRelations.PiiReader,
        [Roles.Partner] = CompanyRelations.Partner,
    };

    /// <summary>
    /// A role as the web app knows it (<c>/api/me</c>) and the company relation that says the caller holds it, in the
    /// company or in some unit (ORG-19).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> HeldRoles = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [Roles.ReferenceAdmin] = CompanyRelations.ReferenceAdmin,
        [Roles.ProductOwner] = CompanyRelations.ProductOwner,
        [Roles.DealManager] = CompanyRelations.DealManager,
        [Roles.ComplianceOfficer] = CompanyRelations.ComplianceOfficer,
        [Roles.Accountant] = CompanyRelations.Accountant,
        [Roles.PiiRead] = CompanyRelations.PiiReader,
        [Roles.Partner] = CompanyRelations.Partner,
        [HeadKey] = CompanyRelations.UnitHead,
    };

    /// <summary>The named policy of an endpoint and the relation of the company it asks (<see cref="Policies"/>).</summary>
    public static readonly IReadOnlyDictionary<string, string> PolicyRelations = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [Policies.Staff] = CompanyRelations.Staff,
        [Policies.Workspace] = CompanyRelations.Workspace,
        [Policies.Origination] = CompanyRelations.Originator,
        [Policies.ReferenceAdmin] = CompanyRelations.ReferenceAdmin,
        [Policies.ProductOwner] = CompanyRelations.ProductOwner,
        [Policies.DealManager] = CompanyRelations.DealManager,
        [Policies.Compliance] = CompanyRelations.ComplianceOfficer,
        [Policies.Accountant] = CompanyRelations.Accountant,
        [Policies.PiiRead] = CompanyRelations.PiiReader,
        [Policies.Informing] = CompanyRelations.Informing,
    };

    /// <summary>
    /// Every company relation a caller is checked for once per request: the roles, the policies and whether a role is
    /// held in some units only (ORG-19), which is when the request needs the units of that role.
    /// </summary>
    public static readonly IReadOnlyList<string> CallerRelations = RoleRelations.Values.Concat(HeldRoles.Values).Concat(PolicyRelations.Values)
        .Concat(UnitRoles.Values.Select(r => r.Somewhere)).Distinct().Order(StringComparer.Ordinal).ToArray();

    public static string User(string subject) => $"user:{subject}";

    public static string Role(string role) => $"role:{role}";

    public static string RoleAssignees(string role) => $"role:{role}#assignee";

    public static string Unit(long id) => $"{UnitType}:{id.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The id of <c>org_unit:17</c>; <c>null</c> for anything else.</summary>
    public static long? UnitId(string @object) =>
        @object.StartsWith(UnitType + ":", StringComparison.Ordinal)
        && long.TryParse(@object.AsSpan(UnitType.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? id
            : null;

    /// <summary>The subject of <c>user:…</c>; <c>null</c> for a userset or another type.</summary>
    public static string? Subject(string user) => user.StartsWith("user:", StringComparison.Ordinal) ? user["user:".Length..] : null;

    /// <summary>The model in OpenFGA's JSON form, embedded from deploy/openfga/leasecore.json.</summary>
    public static string Json()
    {
        using var stream = typeof(AccessModel).Assembly.GetManifestResourceStream("LeaseCore.Authorization.Model.json")
            ?? throw new InvalidOperationException("The authorization model is not embedded.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>What the API writes next to the model: a realm role in the token means the company relation.</summary>
    public static IReadOnlyList<AccessTuple> RoleWiring() =>
        RoleRelations.Select(r => new AccessTuple(RoleAssignees(r.Key), r.Value, Company)).ToArray();
}
