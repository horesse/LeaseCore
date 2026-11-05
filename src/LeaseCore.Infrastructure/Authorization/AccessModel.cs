using System.Globalization;
using LeaseCore.SharedKernel.Security;

namespace LeaseCore.Infrastructure.Authorization;

/// <summary>
/// The names of the authorization model in OpenFGA (deploy/openfga/leasecore.fga, docs/authorization.md): object types,
/// relations, the one company object and how the permissions of the role constructor (<see cref="Permissions"/>) and the
/// named policies (<see cref="Policies"/>) map onto relations.
/// </summary>
public static class AccessModel
{
    /// <summary>The leasing company: its employees, its partners and the assignments to the whole company.</summary>
    public const string Company = "company:leasecore";

    /// <summary>The condition of an assignment (design A8): it counts from <c>starts_at</c> to <c>ends_at</c>, a check passes <c>current_time</c>.</summary>
    public const string PeriodCondition = "active_period";

    public const string UnitType = "org_unit";

    public const string AccountType = "account";

    public const string AssignmentType = "assignment";

    public const string RoleType = "access_role";

    /// <summary>The end of an assignment without one: OpenFGA's timestamps stop at year 9999.</summary>
    public static readonly DateTimeOffset Forever = new(9999, 12, 31, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Relations of <c>company</c>.</summary>
    public static class CompanyRelations
    {
        public const string Employee = "employee";
        public const string Partner = "partner";
        public const string Granted = "granted";
    }

    /// <summary>Relations of <c>account</c>: what one user holds anywhere, which the named policies read.</summary>
    public static class AccountRelations
    {
        public const string Company = "company";
        public const string Held = "held";
        public const string Staff = "staff";
        public const string Partner = "partner";
        public const string Workspace = "workspace";
        public const string PartyOriginate = "party_originate";
        public const string ApplicationOriginate = "application_originate";
    }

    /// <summary>Relations of <c>assignment</c>.</summary>
    public static class AssignmentRelations
    {
        public const string Role = "role";
        public const string Holder = "holder";
    }

    /// <summary>Relations of <c>org_unit</c> besides the permissions.</summary>
    public static class UnitRelations
    {
        public const string Company = "company";
        public const string Parent = "parent";

        /// <summary>An assignment that holds in the unit and every unit below it.</summary>
        public const string Granted = "granted";

        /// <summary>An assignment that holds in this unit only.</summary>
        public const string GrantedHere = "granted_here";
    }

    /// <summary>The relation of a permission: <c>party.write</c> → <c>party_write</c>.</summary>
    public static string RelationOf(string permission) => permission.Replace('.', '_');

    /// <summary>The permission of a relation, if it is one.</summary>
    public static string? PermissionOf(string relation) =>
        Permissions.ByCode.ContainsKey(relation.Replace('_', '.')) ? relation.Replace('_', '.') : null;

    /// <summary>The permissions held in units (each a relation of <c>org_unit</c> and of the company).</summary>
    public static readonly IReadOnlyList<string> UnitPermissions =
        Permissions.All.Where(p => p.Scope == PermissionScope.Unit).Select(p => p.Code).ToArray();

    /// <summary>The named policy of an endpoint and the relation of the caller's account it asks (<see cref="Policies"/>).</summary>
    public static readonly IReadOnlyDictionary<string, string> PolicyRelations = new (string Policy, string Relation)[]
        {
            (Policies.Staff, AccountRelations.Staff),
            (Policies.Workspace, AccountRelations.Workspace),
            (Policies.PartyOriginate, AccountRelations.PartyOriginate),
            (Policies.ApplicationOriginate, AccountRelations.ApplicationOriginate),
        }
        .Concat(Permissions.All.Select(p => (Policy: p.Code, p.Relation)))
        .ToDictionary(p => p.Policy, p => p.Relation, StringComparer.Ordinal);

    /// <summary>
    /// ORG-19: the permission held in units that a write endpoint's policy asks: such a request changes only records of
    /// the units where the caller holds it (<c>UnitScope.EnsureWritable</c>). Reading permissions are not here: they
    /// decide what is seen, not what is changed.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> PolicyWrites = new (string Policy, string Permission)[]
        {
            (Policies.PartyOriginate, Permissions.PartyWrite),
            (Policies.ApplicationOriginate, Permissions.ApplicationWrite),
        }
        .Concat(UnitPermissions.Where(p => !Permissions.Reads.Contains(p)).Select(p => (Policy: p, Permission: p)))
        .ToDictionary(p => p.Policy, p => p.Permission, StringComparer.Ordinal);

    /// <summary>Every relation of the caller's account checked once per request: the policies and the permissions.</summary>
    public static readonly IReadOnlyList<string> CallerRelations = PolicyRelations.Values.Append(AccountRelations.Partner)
        .Distinct().Order(StringComparer.Ordinal).ToArray();

    /// <summary>A Keycloak realm role and the company relation it means; the token's roles come to every check as contextual tuples.</summary>
    public static readonly IReadOnlyDictionary<string, string> RoleRelations = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [Roles.Partner] = CompanyRelations.Partner,
    };

    public static string User(string subject) => $"user:{subject}";

    public static string Role(string role) => $"role:{role}";

    public static string RoleAssignees(string role) => $"role:{role}#assignee";

    public static string Account(string subject) => $"{AccountType}:{subject}";

    public static string AccessRole(long id) => $"{RoleType}:{id.ToString(CultureInfo.InvariantCulture)}";

    public static string Assignment(long id) => $"{AssignmentType}:{id.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The base role of an employee in their own unit: not stored as an assignment, it follows the employee.</summary>
    public static string BaseAssignment(long employeeId) => $"{AssignmentType}:base-{employeeId.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>Everyone: a role holds a permission for whoever holds the role (<c>user:*</c>).</summary>
    public const string Everyone = "user:*";

    public static string Unit(long id) => $"{UnitType}:{id.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The id of <c>org_unit:17</c>; <c>null</c> for anything else.</summary>
    public static long? UnitId(string @object) =>
        @object.StartsWith(UnitType + ":", StringComparison.Ordinal)
        && long.TryParse(@object.AsSpan(UnitType.Length + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? id
            : null;

    /// <summary>The subject of <c>user:…</c>; <c>null</c> for a userset or another type.</summary>
    public static string? Subject(string user) => user.StartsWith("user:", StringComparison.Ordinal) && user != Everyone ? user["user:".Length..] : null;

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
