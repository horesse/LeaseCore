using LeaseCore.SharedKernel.Messaging;

namespace LeaseCore.Platform.Contracts;

/// <summary>
/// The Kafka topics between the platform and LeaseCore (docs/platform.md). Both sides declare them with these names and
/// partitions, so whichever starts first creates them with the same specification.
/// </summary>
public static class PlatformTopics
{
    /// <summary><see cref="TenantChanged"/>: every LeaseCore process reads it (a broadcast), each keeps the catalog in memory.</summary>
    public const string Tenants = "platform-tenants";

    /// <summary><see cref="TenantProvisioningRequested"/> and <see cref="TenantMoveSchemaRequested"/>: one LeaseCore process does the work.</summary>
    public const string Provisioning = "platform-provisioning";

    /// <summary>LeaseCore's answers and reports to the platform: preparation, the schema of a move, the usage.</summary>
    public const string Tenancy = "tenancy";

    public const int Partitions = 3;
}

/// <summary>
/// A company as LeaseCore knows it: the record of the platform's catalog (the view <c>catalog.leasecore_tenants</c>).
/// No secret is in it: LeaseCore reaches the database with its own credentials of the cluster.
/// </summary>
/// <param name="Id">The company's code: the first label of its host and the Keycloak organization alias.</param>
/// <param name="Name">The company's name.</param>
/// <param name="Status"><c>Provisioning</c>, <c>Trial</c>, <c>Active</c>, <c>Grace</c>, <c>Suspended</c> or <c>Disabled</c>.</param>
/// <param name="Reason">Why it is suspended or closed, in words for its staff.</param>
/// <param name="Since">When the status began.</param>
/// <param name="DataKeptUntil">A closed company's data is kept until this day.</param>
/// <param name="Features">The paid functions it has: its plan's, the ones it bought and the exceptions, computed by the platform.</param>
/// <param name="Cluster">The database cluster: LeaseCore's connection string <c>cluster-&lt;cluster&gt;</c>.</param>
/// <param name="Database">The company's database on the cluster.</param>
/// <param name="Bucket">The bucket of its files.</param>
/// <param name="Demo">The demo data of development goes into it: the org tree of the spec and the staff of the dev realm.</param>
/// <param name="Plan">The name of its plan, for its administrators.</param>
/// <param name="Quotas">The limits of its plan; none is no limit.</param>
/// <param name="UnpaidInvoice">The overdue invoice that holds it in the grace period, suspended or closed.</param>
/// <param name="Maintenance">
/// The platform works on its database (a move to another cluster): reads work, writes and jobs wait. The words are for its staff.
/// </param>
/// <param name="Role">
/// The company's own PostgreSQL role that owns its database (docs/multitenancy.md, «Роль на компанию»), its password in
/// OpenBao; <see langword="null"/>: the cluster's credentials, a company from before the roles.
/// </param>
public sealed record TenantRecord(
    string Id,
    string Name,
    string Status,
    string? Reason,
    DateTimeOffset? Since,
    DateOnly? DataKeptUntil,
    IReadOnlyList<string> Features,
    string Cluster,
    string Database,
    string Bucket,
    bool Demo = false,
    string? Plan = null,
    IReadOnlyList<TenantQuota>? Quotas = null,
    UnpaidInvoice? UnpaidInvoice = null,
    string? Maintenance = null,
    string? Role = null);

/// <summary>
/// The company's first administrator: LeaseCore creates their account with Keycloak's invitation, and they complete their
/// employee card of the head office at the first sign-in (the platform keeps no birth date or document).
/// </summary>
public sealed record TenantAdministrator(string Email, string LastName, string FirstName, string? MiddleName = null, string? PersonnelNumber = null);

/// <summary>The platform changed a company: its status, plan, functions or name. LeaseCore takes the record as it is.</summary>
public sealed record TenantChanged(TenantRecord Tenant) : IIntegrationEvent;

/// <summary>
/// The platform created the company's database and Keycloak organization: LeaseCore migrates it, seeds the reference data,
/// creates the head office and the first administrator, and answers <see cref="TenantPrepared"/> or
/// <see cref="TenantPreparationFailed"/>. Sent again by the retry button; LeaseCore does each step only once.
/// </summary>
public sealed record TenantProvisioningRequested(TenantRecord Tenant, TenantAdministrator Administrator) : IIntegrationEvent;

/// <summary>LeaseCore prepared the company: it can work.</summary>
public sealed record TenantPrepared(string TenantId) : IIntegrationEvent;

/// <summary>LeaseCore could not prepare the company; <paramref name="Error"/> is for the platform's engineer.</summary>
public sealed record TenantPreparationFailed(string TenantId, string Error) : IIntegrationEvent;

/// <summary>
/// The platform moves the company to another cluster (docs/operations.md, «Перенос между кластерами») and created its
/// empty database <paramref name="Database"/> on <paramref name="Cluster"/>: LeaseCore creates the schema of every module
/// there, without data (the logical replication copies the rows), and answers <see cref="TenantMoveSchemaPrepared"/> or
/// <see cref="TenantMoveSchemaFailed"/>. Can run again.
/// </summary>
public sealed record TenantMoveSchemaRequested(string MoveId, TenantRecord Tenant, string Cluster, string Database) : IIntegrationEvent;

/// <summary>LeaseCore created the schema of the company in the target database of its move.</summary>
public sealed record TenantMoveSchemaPrepared(string MoveId, string TenantId) : IIntegrationEvent;

/// <summary>LeaseCore could not create the schema in the target database; <paramref name="Error"/> is for the platform's engineer.</summary>
public sealed record TenantMoveSchemaFailed(string MoveId, string TenantId, string Error) : IIntegrationEvent;

/// <summary>
/// The company's database moves to <paramref name="Cluster"/> and that cluster keeps files and search of its own
/// (docs/operations.md, «Места данных»): LeaseCore copies what each place of the company's data keeps outside its
/// database (the bucket's files, the contract index) to the target's places. A first pass (<paramref name="Final"/> false)
/// copies while the company works; the final one, while it is read-only, copies what changed since and rebuilds the
/// index. Places the two clusters share are left alone. Answers <see cref="TenantMoveDataCopied"/> or
/// <see cref="TenantMoveDataFailed"/>; can run again.
/// </summary>
public sealed record TenantMoveDataRequested(string MoveId, TenantRecord Tenant, string Cluster, string Database, bool Final) : IIntegrationEvent;

/// <summary>LeaseCore copied the company's data outside its database to the target's places; <paramref name="Files"/> files were copied.</summary>
public sealed record TenantMoveDataCopied(string MoveId, string TenantId, bool Final, int Files) : IIntegrationEvent;

/// <summary>LeaseCore could not copy the company's files or index; <paramref name="Error"/> is for the platform's engineer.</summary>
public sealed record TenantMoveDataFailed(string MoveId, string TenantId, bool Final, string Error) : IIntegrationEvent;

/// <summary>
/// The company left <paramref name="Cluster"/> and its old database there is dropped: LeaseCore removes the copies of its
/// files (<paramref name="Bucket"/>) and its index at that cluster's places of data, unless the company still uses them.
/// Nothing is answered; running again is harmless.
/// </summary>
public sealed record TenantSiteCleanupRequested(string TenantId, string Bucket, string Cluster) : IIntegrationEvent;

/// <summary>
/// The platform restored the company's database as it was at a moment into <paramref name="Database"/> beside the current
/// one, on the company's cluster (docs/operations.md, «Восстановление на момент времени»), and is about to switch the
/// company to it: LeaseCore brings that database's schema up to its own version (the modules' migrations, Marten's and
/// Wolverine's tables) and answers <see cref="TenantRestoreSchemaPrepared"/> or <see cref="TenantRestoreSchemaFailed"/>.
/// Can run again.
/// </summary>
public sealed record TenantRestoreSchemaRequested(string RestoreId, TenantRecord Tenant, string Database) : IIntegrationEvent;

/// <summary>LeaseCore updated the schema of the restored database.</summary>
public sealed record TenantRestoreSchemaPrepared(string RestoreId, string TenantId) : IIntegrationEvent;

/// <summary>LeaseCore could not update the restored database; <paramref name="Error"/> is for the platform's engineer.</summary>
public sealed record TenantRestoreSchemaFailed(string RestoreId, string TenantId, string Error) : IIntegrationEvent;

/// <summary>
/// The platform deletes a company (docs/platform.md, «Удаление компании»): one process of LeaseCore removes what the
/// company keeps outside its database (the bucket, the OpenFGA store, the contract index) and answers
/// <see cref="TenantDataDeleted"/> or <see cref="TenantDataDeletionFailed"/>; the platform drops the database itself.
/// </summary>
public sealed record TenantDeletionRequested(TenantRecord Tenant) : IIntegrationEvent;

/// <summary>LeaseCore removed what the company kept outside its database.</summary>
public sealed record TenantDataDeleted(string TenantId) : IIntegrationEvent;

/// <summary>LeaseCore could not remove the company's data; the platform shows the reason and offers to repeat.</summary>
public sealed record TenantDataDeletionFailed(string TenantId, string Error) : IIntegrationEvent;
