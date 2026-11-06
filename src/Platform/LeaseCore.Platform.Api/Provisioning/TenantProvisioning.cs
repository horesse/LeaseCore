using LeaseCore.Platform.Api.Domain;
using LeaseCore.Platform.Api.Persistence;
using LeaseCore.Platform.Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Wolverine;
using Wolverine.Persistence.Sagas;

namespace LeaseCore.Platform.Api.Provisioning;

/// <summary>Where the preparation of a company is.</summary>
public enum ProvisioningStep
{
    /// <summary>The company's database on the cluster.</summary>
    Database,

    /// <summary>The company's organization in the Keycloak realm of LeaseCore.</summary>
    Organization,

    /// <summary>LeaseCore migrates the database, seeds the reference data and invites the first administrator.</summary>
    LeaseCore,

    /// <summary>The company works (trial).</summary>
    Done,
}

/// <summary>Starts the preparation of a company just registered in the catalog.</summary>
public sealed record StartTenantProvisioning(string Id);

/// <summary>Step 1: the database.</summary>
public sealed record CreateTenantDatabase(string Id);

/// <summary>Step 2: the Keycloak organization.</summary>
public sealed record CreateTenantOrganization(string Id);

/// <summary>Step 3 again: LeaseCore did not answer or failed; the administrator pressed «Повторить».</summary>
public sealed record RequestTenantPreparation(string Id);

/// <summary>The retry button: the failed step runs again.</summary>
public sealed record RetryTenantProvisioning(string Id);

/// <summary>
/// The preparation of a company (docs/platform.md), a Wolverine saga stored with the catalog: the database on the
/// cluster, the Keycloak organization, then LeaseCore through Kafka (<see cref="TenantProvisioningRequested"/>), which
/// answers <see cref="TenantPrepared"/> or <see cref="TenantPreparationFailed"/>. A failed step stops the saga with its
/// error; <see cref="RetryTenantProvisioning"/> runs it again. Every step can run twice without harm. The saga is kept
/// after it is done: the card shows how the company was prepared.
/// </summary>
public sealed class TenantProvisioning : Saga
{
    /// <summary>The company's code.</summary>
    public string Id { get; set; } = null!;

    public ProvisioningStep Step { get; set; }

    /// <summary>Why the current step failed; <see langword="null"/> while it runs or after it succeeded.</summary>
    public string? Error { get; set; }

    /// <summary>How many times a step was retried.</summary>
    public int Retries { get; set; }

    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset? FinishedAt { get; set; }

    public static (TenantProvisioning, CreateTenantDatabase) Start(StartTenantProvisioning command, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(command);
        var now = clock.GetUtcNow();
        return (new TenantProvisioning { Id = command.Id, Step = ProvisioningStep.Database, StartedAt = now, UpdatedAt = now }, new CreateTenantDatabase(command.Id));
    }

    public async Task<CreateTenantOrganization?> Handle(
        CreateTenantDatabase command, PlatformDbContext db, ClusterDatabases clusters, TenantRoles roles, TimeProvider clock, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        var tenant = await db.Tenants.SingleAsync(t => t.Id == Id, ct);
        try
        {
            await clusters.CreateAsync(tenant.Cluster, tenant.Database, ct);
            if (roles.IsConfigured)
            {
                tenant.UseRole(await roles.EnsureAsync(tenant.Id, tenant.Cluster, tenant.Database, ct));
            }
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException or HttpRequestException)
        {
            Fail(db, e.Message, clock);
            return null;
        }

        Advance(
            db, ProvisioningStep.Organization,
            tenant.Role is { } role ? $"База {tenant.Database} создана на кластере {tenant.Cluster}, владелец {role}" : $"База {tenant.Database} создана на кластере {tenant.Cluster}",
            clock);
        return new CreateTenantOrganization(Id);
    }

    public async Task<OutgoingMessages> Handle(
        CreateTenantOrganization command, PlatformDbContext db, KeycloakOrganizations organizations, TimeProvider clock, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        var tenant = await db.Tenants.SingleAsync(t => t.Id == Id, ct);
        try
        {
            await organizations.EnsureAsync(tenant.Id, tenant.Name, ct);
        }
        catch (Exception e) when (e is HttpRequestException or InvalidOperationException or TaskCanceledException)
        {
            Fail(db, e.Message, clock);
            return [];
        }

        Advance(db, ProvisioningStep.LeaseCore, $"Организация {tenant.Id} создана в Keycloak", clock);
        return RequestLeaseCore(tenant);
    }

    public async Task<OutgoingMessages> Handle(RequestTenantPreparation command, PlatformDbContext db, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        return RequestLeaseCore(await db.Tenants.SingleAsync(t => t.Id == Id, ct));
    }

    public async Task<TenantChanged?> Handle(
        [SagaIdentityFrom(nameof(TenantPrepared.TenantId))] TenantPrepared message, PlatformDbContext db, TimeProvider clock, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (Step != ProvisioningStep.LeaseCore)
        {
            // An answer to a request sent twice: the company is prepared already.
            return null;
        }

        var tenant = await db.Tenants.SingleAsync(t => t.Id == Id, ct);
        var plan = await db.Plans.SingleAsync(p => p.Code == tenant.PlanCode, ct);
        var now = clock.GetUtcNow();
        tenant.Prepared(plan, now, DateOnly.FromDateTime(clock.GetLocalNow().DateTime));
        Advance(db, ProvisioningStep.Done, $"LeaseCore подготовил компанию, пробный период до {tenant.TrialEndsOn:dd.MM.yyyy}", clock);
        FinishedAt = now;
        return new TenantChanged(tenant.ToRecord());
    }

    public void Handle(
        [SagaIdentityFrom(nameof(TenantPreparationFailed.TenantId))] TenantPreparationFailed message, PlatformDbContext db, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (Step == ProvisioningStep.LeaseCore)
        {
            Fail(db, message.Error, clock);
        }
    }

    public object? Handle(RetryTenantProvisioning command, PlatformDbContext db, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (Step == ProvisioningStep.Done)
        {
            return null;
        }

        Error = null;
        Retries++;
        UpdatedAt = clock.GetUtcNow();
        db.Journal.Add(JournalEntry.Write(UpdatedAt, "platform", Id, "tenant.provisioning.retry", $"Повтор шага «{Title(Step)}»"));
        return Step switch
        {
            ProvisioningStep.Database => new CreateTenantDatabase(Id),
            ProvisioningStep.Organization => new CreateTenantOrganization(Id),
            _ => new RequestTenantPreparation(Id),
        };
    }

    /// <summary>The step in words for the card.</summary>
    public static string Title(ProvisioningStep step) => step switch
    {
        ProvisioningStep.Database => "База данных",
        ProvisioningStep.Organization => "Организация в Keycloak",
        ProvisioningStep.LeaseCore => "Миграции, НСИ и администратор в LeaseCore",
        _ => "Готово",
    };

    private static OutgoingMessages RequestLeaseCore(Tenant tenant) =>
    [
        // Every process of LeaseCore learns the company first (it answers 503 until it is prepared), one of them prepares it.
        new TenantChanged(tenant.ToRecord()),
        new TenantProvisioningRequested(tenant.ToRecord(), tenant.Administrator()),
    ];

    private void Advance(PlatformDbContext db, ProvisioningStep next, string done, TimeProvider clock)
    {
        UpdatedAt = clock.GetUtcNow();
        Error = null;
        Step = next;
        db.Journal.Add(JournalEntry.Write(UpdatedAt, "platform", Id, "tenant.provisioning", done));
    }

    private void Fail(PlatformDbContext db, string error, TimeProvider clock)
    {
        UpdatedAt = clock.GetUtcNow();
        Error = error.Length > 4000 ? error[..4000] : error;
        db.Journal.Add(JournalEntry.Write(UpdatedAt, "platform", Id, "tenant.provisioning.failed", $"Шаг «{Title(Step)}» не выполнен: {Error}"));
    }
}
