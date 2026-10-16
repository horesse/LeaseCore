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

    /// <summary><see cref="TenantProvisioningRequested"/>: one LeaseCore process prepares the company.</summary>
    public const string Provisioning = "platform-provisioning";

    /// <summary><see cref="TenantPrepared"/>, <see cref="TenantPreparationFailed"/> and <see cref="TenantUsageReported"/>: from LeaseCore to the platform.</summary>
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
    UnpaidInvoice? UnpaidInvoice = null);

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
