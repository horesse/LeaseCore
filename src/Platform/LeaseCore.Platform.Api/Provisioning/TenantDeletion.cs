using LeaseCore.Platform.Api.Backups;
using LeaseCore.Platform.Api.Clusters;
using LeaseCore.Platform.Api.Domain;
using LeaseCore.Platform.Api.Persistence;
using LeaseCore.Platform.Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Wolverine;
using Wolverine.Persistence.Sagas;

namespace LeaseCore.Platform.Api.Provisioning;

/// <summary>Where the deletion of a company is.</summary>
public enum DeletionStep
{
    /// <summary>LeaseCore removes the bucket, the OpenFGA store and the contract index.</summary>
    LeaseCore,

    /// <summary>The company's database on its cluster, and what moves and restores left of it.</summary>
    Database,

    /// <summary>The company's organization in Keycloak with its accounts.</summary>
    Organization,

    /// <summary>The company's data is gone; the catalog keeps its record, invoices and journal.</summary>
    Done,
}

/// <summary>Starts the deletion of a closed company: by hand or when its data's keeping ended (<see cref="PurgeClosedTenants"/>).</summary>
public sealed record StartTenantDeletion(string TenantId, string By, string Why);

/// <summary>Step 1 again: LeaseCore did not answer or failed.</summary>
public sealed record RequestTenantDataDeletion(string Id);

/// <summary>Step 2: the databases.</summary>
public sealed record DropTenantDatabases(string Id);

/// <summary>Step 3: the Keycloak organization.</summary>
public sealed record DeleteTenantOrganization(string Id);

/// <summary>The retry button: the failed step runs again.</summary>
public sealed record RetryTenantDeletion(string Id);

/// <summary>The day's sweep of the closed companies whose data is kept no longer (<see cref="Tenant.DataKeptDays"/>).</summary>
public sealed record PurgeClosedTenants;

/// <summary>
/// The deletion of a closed company (docs/platform.md, «Удаление компании»), a Wolverine saga kept with the catalog: LeaseCore
/// removes what the company keeps outside its database (<see cref="TenantDeletionRequested"/>), then the company is
/// «Удалён» and every process of LeaseCore forgets it, then the platform drops its database with the leftovers of its moves
/// and restores, and last the Keycloak organization with the accounts of its people. The catalog keeps the record without
/// the administrator's personal data, the invoices and the journal. A failed step stops with its error; every step can run
/// again.
/// </summary>
public sealed class TenantDeletion : Saga
{
    /// <summary>The company's code.</summary>
    public string Id { get; set; } = null!;

    public DeletionStep Step { get; set; }

    /// <summary>Why the company is deleted, for the journal.</summary>
    public string Why { get; set; } = null!;

    public string? Error { get; set; }

    public int Retries { get; set; }

    /// <summary>The databases dropped, with the cluster: <c>shared/leasecore_neman</c>.</summary>
    public List<string> Databases { get; set; } = [];

    /// <summary>The Keycloak accounts deleted with the organization.</summary>
    public int Accounts { get; set; }

    public string StartedBy { get; set; } = null!;

    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset? FinishedAt { get; set; }

    /// <summary>
    /// How long the platform waits after it told LeaseCore the company is deleted before it drops the database
    /// (<c>Platform:Deletion:DropDelay</c>): the processes restart and let go of their connections.
    /// </summary>
    public static TimeSpan DropDelay(IConfiguration configuration) =>
        configuration.GetValue("Platform:Deletion:DropDelay", TimeSpan.FromSeconds(15));

    public static async Task<(TenantDeletion, TenantDeletionRequested)> Start(StartTenantDeletion command, PlatformDbContext db, TimeProvider clock, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        var tenant = await db.Tenants.AsNoTracking().SingleAsync(t => t.Id == command.TenantId, ct);
        var now = clock.GetUtcNow();
        db.Journal.Add(JournalEntry.Write(now, command.By, tenant.Id, "tenant.deletion", $"Удаление данных компании «{tenant.Name}»: {command.Why}"));
        return (
            new TenantDeletion { Id = tenant.Id, Step = DeletionStep.LeaseCore, Why = command.Why, StartedBy = command.By, StartedAt = now, UpdatedAt = now },
            new TenantDeletionRequested(tenant.ToRecord()));
    }

    public async Task<TenantDeletionRequested> Handle(RequestTenantDataDeletion command, PlatformDbContext db, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        return new TenantDeletionRequested((await db.Tenants.AsNoTracking().SingleAsync(t => t.Id == Id, ct)).ToRecord());
    }

    public async Task<OutgoingMessages> Handle(
        [SagaIdentityFrom(nameof(TenantDataDeleted.TenantId))] TenantDataDeleted message, PlatformDbContext db, IConfiguration configuration,
        TimeProvider clock, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (Step != DeletionStep.LeaseCore)
        {
            // An answer to a request sent twice.
            return [];
        }

        var tenant = await db.Tenants.SingleAsync(t => t.Id == Id, ct);
        tenant.Move(TenantStatus.Deleted, null, clock.GetUtcNow(), "platform");
        Advance(db, DeletionStep.Database, "LeaseCore удалил файлы, права OpenFGA и индекс договоров; компания удалена из каталога", clock);

        // Every process of LeaseCore forgets the company (and restarts), then the database goes.
        return [new TenantChanged(tenant.ToRecord()), new DropTenantDatabases(Id).DelayedFor(DropDelay(configuration))];
    }

    public void Handle(
        [SagaIdentityFrom(nameof(TenantDataDeletionFailed.TenantId))] TenantDataDeletionFailed message, PlatformDbContext db, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (Step == DeletionStep.LeaseCore)
        {
            Fail(db, message.Error, clock);
        }
    }

    public async Task<OutgoingMessages> Handle(
        DropTenantDatabases command, PlatformDbContext db, ClusterDatabases clusters, TenantRoles roles, TimeProvider clock, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (Step != DeletionStep.Database)
        {
            return [];
        }

        var tenant = await db.Tenants.SingleAsync(t => t.Id == Id, ct);
        var now = clock.GetUtcNow();
        try
        {
            await clusters.DropAsync(tenant.Cluster, tenant.Database, ct);
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException)
        {
            Fail(db, e.Message, clock);
            return [];
        }

        Dropped(tenant.Cluster, tenant.Database);

        // What its moves and restores left behind goes with it, whatever its keeping.
        var used = await Leftovers.UsedAsync(db, ct);
        var cleanups = new OutgoingMessages();
        foreach (var move in await db.Moves.Where(m => m.TenantId == Id && m.Step == MoveStep.Done && m.PurgedAt == null).ToListAsync(ct))
        {
            if (!await Leftovers.DropMoveSourceAsync(db, clusters, move, used, "platform", "компания удалена", now, cleanups, ct))
            {
                Fail(db, $"Кластер {move.FromCluster} не ответил: старая база {move.Database} осталась.", clock);
                return [];
            }

            Dropped(move.FromCluster, move.Database);
        }

        foreach (var restore in await db.Restores.Where(r => r.TenantId == Id && r.Step == RestoreStep.Done && r.PurgedAt == null).ToListAsync(ct))
        {
            if (!await Leftovers.DropRestoreLeftoverAsync(db, clusters, restore, used, "platform", "компания удалена", now, ct))
            {
                Fail(db, $"Кластер {restore.Cluster} не ответил: база {restore.Leftover} осталась.", clock);
                return [];
            }

            Dropped(restore.Cluster, restore.Leftover);
        }

        // Its role went with its last database on each cluster (ClusterDatabases.DropAsync); its password goes too.
        try
        {
            await roles.ForgetAsync(Id, ct);
        }
        catch (HttpRequestException e)
        {
            Fail(db, e.Message, clock);
            return [];
        }

        Advance(db, DeletionStep.Organization, $"Удалены базы: {string.Join(", ", Databases)}", clock);
        cleanups.Add(new DeleteTenantOrganization(Id));
        return cleanups;
    }

    public async Task Handle(DeleteTenantOrganization command, PlatformDbContext db, KeycloakOrganizations organizations, TimeProvider clock, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (Step != DeletionStep.Organization)
        {
            return;
        }

        try
        {
            Accounts = await organizations.DeleteAsync(Id, ct);
        }
        catch (Exception e) when (e is HttpRequestException or InvalidOperationException or TaskCanceledException)
        {
            Fail(db, e.Message, clock);
            return;
        }

        var tenant = await db.Tenants.SingleAsync(t => t.Id == Id, ct);
        tenant.Forget();
        Advance(db, DeletionStep.Done, $"Организация {Id} удалена из Keycloak, учётных записей удалено: {Accounts}; данные компании удалены", clock);
        FinishedAt = UpdatedAt;
    }

    public object? Handle(RetryTenantDeletion command, PlatformDbContext db, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (Step == DeletionStep.Done)
        {
            return null;
        }

        Error = null;
        Retries++;
        UpdatedAt = clock.GetUtcNow();
        db.Journal.Add(JournalEntry.Write(UpdatedAt, "platform", Id, "tenant.deletion.retry", $"Повтор шага удаления «{Title(Step)}»"));
        return Step switch
        {
            DeletionStep.LeaseCore => new RequestTenantDataDeletion(Id),
            DeletionStep.Database => new DropTenantDatabases(Id),
            _ => new DeleteTenantOrganization(Id),
        };
    }

    public static string Title(DeletionStep step) => step switch
    {
        DeletionStep.LeaseCore => "Файлы, права и поиск в LeaseCore",
        DeletionStep.Database => "Базы данных",
        DeletionStep.Organization => "Организация и учётные записи в Keycloak",
        _ => "Готово",
    };

    private void Dropped(string cluster, string database)
    {
        var name = $"{cluster}/{database}";
        if (!Databases.Contains(name))
        {
            Databases.Add(name);
        }
    }

    private void Advance(PlatformDbContext db, DeletionStep next, string done, TimeProvider clock)
    {
        UpdatedAt = clock.GetUtcNow();
        Error = null;
        Step = next;
        db.Journal.Add(JournalEntry.Write(UpdatedAt, "platform", Id, "tenant.deletion", done));
    }

    private void Fail(PlatformDbContext db, string error, TimeProvider clock)
    {
        UpdatedAt = clock.GetUtcNow();
        Error = error.Length > 4000 ? error[..4000] : error;
        db.Journal.Add(JournalEntry.Write(UpdatedAt, "platform", Id, "tenant.deletion.failed", $"Шаг удаления «{Title(Step)}» не выполнен: {Error}"));
    }
}

/// <summary>
/// Deletes the closed companies whose data's keeping ended (<see cref="Tenant.DataKeptUntil"/> is past): the day's run of
/// the platform, one saga each.
/// </summary>
public static class PurgeClosedTenantsHandler
{
    public static async Task<OutgoingMessages> Handle(PurgeClosedTenants message, PlatformDbContext db, TimeProvider clock, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
        // A company being moved or restored waits for the next day: its databases are changing.
        var started = await db.Deletions.Select(d => d.Id)
            .Union(db.Moves.Where(m => m.Step != MoveStep.Done && m.Step != MoveStep.Cancelled).Select(m => m.TenantId))
            .Union(db.Restores.Where(r => r.Step != RestoreStep.Done && r.Step != RestoreStep.Cancelled).Select(r => r.TenantId))
            .ToListAsync(ct);
        var due = await db.Tenants.AsNoTracking()
            .Where(t => t.Status == TenantStatus.Disabled && t.DataKeptUntil != null && t.DataKeptUntil < today && !started.Contains(t.Id))
            .Select(t => new { t.Id, t.DataKeptUntil }).ToListAsync(ct);
        var deletions = new OutgoingMessages();
        deletions.AddRange(due.Select(t => new StartTenantDeletion(t.Id, "platform", $"срок хранения данных истёк {t.DataKeptUntil:dd.MM.yyyy}")));
        return deletions;
    }
}
