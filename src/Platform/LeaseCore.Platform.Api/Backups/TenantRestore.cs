using System.Globalization;
using LeaseCore.Platform.Api.Clusters;
using LeaseCore.Platform.Api.Domain;
using LeaseCore.Platform.Api.Persistence;
using LeaseCore.Platform.Api.Provisioning;
using LeaseCore.Platform.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using Wolverine;
using Wolverine.Persistence.Sagas;

namespace LeaseCore.Platform.Api.Backups;

/// <summary>What a restore does with the copy it raises (W7).</summary>
public enum RestoreMode
{
    /// <summary>The copy stays beside the current database, read-only, for reading and comparing; the company works as before.</summary>
    Beside,

    /// <summary>The company switches to the copy: what it wrote after the moment is lost; the current database is kept read-only.</summary>
    Replace,
}

/// <summary>Where a restore of a company's database at a moment is.</summary>
public enum RestoreStep
{
    /// <summary>The backup's cluster is raised at the moment and the company's database is copied out of it.</summary>
    Recover,

    /// <summary>LeaseCore brings the copy's schema to its version (replacement only).</summary>
    Schema,

    /// <summary>The company is read-only, the current database is frozen, the catalog points at the copy (replacement only).</summary>
    Switch,

    /// <summary>The copy is there; with a replacement the company works on it.</summary>
    Done,

    /// <summary>The restore was stopped; the company stays as it was.</summary>
    Cancelled,
}

public sealed record StartTenantRestore(string Id, string TenantId, DateTimeOffset At, RestoreMode Mode, string Reason, string By);

public sealed record CheckTenantRestore(string Id);

public sealed record SwitchTenantRestore(string Id);

public sealed record RetryTenantRestore(string Id);

public sealed record CancelTenantRestore(string Id, string By);


/// <summary>
/// A company's database restored as it was at a moment (docs/operations.md, «Восстановление на момент времени»), a Wolverine
/// saga kept with the catalog. The backups raise the company's database at the moment as a new database beside the current
/// one on its cluster (<see cref="IClusterBackups.RecoverAsync"/>). Beside: the copy turns read-only and the company works
/// as before. Replace: LeaseCore brings the copy's schema to its version, the company goes read-only, the current database
/// is frozen, the catalog points at the copy and LeaseCore's processes start again on it; the replaced database is kept
/// read-only. What restores leave is dropped after <see cref="BackupOptions.KeepDays"/>. A failed step stops with its
/// error; <see cref="RetryTenantRestore"/> runs it again, and before the switch the restore can be cancelled.
/// </summary>
public sealed class TenantRestore : Saga
{
    /// <summary>Between the checks of the recovery.</summary>
    public static readonly TimeSpan Poll = TimeSpan.FromSeconds(5);

    /// <summary>A recovery that is not done by then is stopped with an error.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromHours(3);

    /// <summary>The words LeaseCore shows the company's staff during the switch.</summary>
    public const string MaintenanceText = "Восстанавливаем базу компании из резервной копии. Изменения снова станут доступны через несколько минут.";

    public string Id { get; set; } = null!;

    public string TenantId { get; set; } = null!;

    public string Cluster { get; set; } = null!;

    /// <summary>The company's database when the restore began.</summary>
    public string Database { get; set; } = null!;

    /// <summary>The copy at the moment, beside <see cref="Database"/> on <see cref="Cluster"/>.</summary>
    public string CopyDatabase { get; set; } = null!;

    /// <summary>The moment, UTC.</summary>
    public DateTimeOffset At { get; set; }

    public RestoreMode Mode { get; set; }

    public string Reason { get; set; } = null!;

    public RestoreStep Step { get; set; }

    /// <summary>What the recovery is doing now, in words for the engineer.</summary>
    public string? Progress { get; set; }

    public string? Error { get; set; }

    public int Retries { get; set; }

    /// <summary>The current database is frozen: the switch is under way.</summary>
    public bool Frozen { get; set; }

    public string StartedBy { get; set; } = null!;

    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset? FinishedAt { get; set; }

    /// <summary>The database the restore left (the replaced one, or the copy beside) is dropped after this.</summary>
    public DateTimeOffset? KeepUntil { get; set; }

    public DateTimeOffset? PurgedAt { get; set; }

    /// <summary>The database the restore leaves behind: the copy beside, or the one it replaced.</summary>
    public string Leftover => Mode == RestoreMode.Beside ? CopyDatabase : Database;

    public RecoveryRequest Request => new(Id, Cluster, Database, CopyDatabase, At);

    /// <summary>The copy's name: the company's database and the moment in the business time, <c>lc_neman_1016_1125</c>.</summary>
    public static string CopyName(string database, DateTimeOffset at, TimeZoneInfo zone, int attempt)
    {
        ArgumentNullException.ThrowIfNull(database);
        var local = TimeZoneInfo.ConvertTime(at, zone);
        var suffix = local.ToString("_MMdd_HHmm", CultureInfo.InvariantCulture) + (attempt > 1 ? $"_{attempt}" : "");
        return (database.Length > 40 ? database[..40] : database) + suffix;
    }

    public static async Task<(TenantRestore, CheckTenantRestore)> Start(StartTenantRestore command, PlatformDbContext db, TimeProvider clock, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        var tenant = await db.Tenants.AsNoTracking().SingleAsync(t => t.Id == command.TenantId, ct);
        var taken = await db.Restores.Where(r => r.TenantId == tenant.Id).Select(r => r.CopyDatabase).ToListAsync(ct);
        var zone = clock.LocalTimeZone;
        var attempt = 1;
        while (taken.Contains(CopyName(tenant.Database, command.At, zone, attempt)))
        {
            attempt++;
        }

        var now = clock.GetUtcNow();
        var restore = new TenantRestore
        {
            Id = command.Id,
            TenantId = tenant.Id,
            Cluster = tenant.Cluster,
            Database = tenant.Database,
            CopyDatabase = CopyName(tenant.Database, command.At, zone, attempt),
            At = command.At,
            Mode = command.Mode,
            Reason = command.Reason,
            Step = RestoreStep.Recover,
            StartedBy = command.By,
            StartedAt = now,
            UpdatedAt = now,
        };
        db.Journal.Add(JournalEntry.Write(
            now, command.By, tenant.Id, "tenant.restore",
            $"Восстановление базы {tenant.Database} на {Moment(command.At, zone)} ({Title(command.Mode)}): {command.Reason}"));
        return (restore, new CheckTenantRestore(command.Id));
    }

    public async Task<OutgoingMessages> Handle(
        CheckTenantRestore command, PlatformDbContext db, IClusterBackups backups, LogicalReplication replication, TenantRoles roles,
        IOptions<BackupOptions> options, TimeProvider clock, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (Step != RestoreStep.Recover || Error is not null)
        {
            return [];
        }

        var progress = await backups.RecoverAsync(Request, ct);
        UpdatedAt = clock.GetUtcNow();
        Progress = progress.Text;
        switch (progress.Phase)
        {
            case RecoveryPhase.Failed:
                Fail(db, progress.Error ?? progress.Text, clock);
                return [];
            case RecoveryPhase.Recovering or RecoveryPhase.Copying when UpdatedAt - StartedAt > Limit + Retries * Limit:
                Fail(db, $"Восстановление не закончилось за {Limit.TotalHours:0} ч: {progress.Text}.", clock);
                return [];
            case RecoveryPhase.Recovering or RecoveryPhase.Copying:
                return [new CheckTenantRestore(Id).DelayedFor(Poll)];
        }

        // The copy is on the company's cluster; what raised it is not needed any more.
        await backups.CleanupAsync(Request, ct);

        // The copy came without owners: it is the company's role's, as its database is.
        if (await db.Tenants.Where(t => t.Id == TenantId).Select(t => t.Role).SingleAsync(ct) is not null)
        {
            try
            {
                await roles.EnsureAsync(TenantId, Cluster, CopyDatabase, ct);
            }
            catch (Exception e) when (e is NpgsqlException or InvalidOperationException or HttpRequestException)
            {
                Fail(db, e.Message, clock);
                return [];
            }
        }

        if (Mode == RestoreMode.Beside)
        {
            try
            {
                await replication.FreezeAsync(Cluster, CopyDatabase, ct);
            }
            catch (NpgsqlException e)
            {
                Fail(db, e.Message, clock);
                return [];
            }

            KeepUntil = UpdatedAt.AddDays(options.Value.KeepDays);
            Advance(db, RestoreStep.Done, $"Копия на {Moment(At, clock.LocalTimeZone)} поднята рядом: база {CopyDatabase} на кластере {Cluster}, только для чтения, хранится до {Day(KeepUntil.Value, clock.LocalTimeZone)}", clock);
            FinishedAt = UpdatedAt;
            return [];
        }

        Advance(db, RestoreStep.Schema, $"Копия на {Moment(At, clock.LocalTimeZone)} поднята: база {CopyDatabase} на кластере {Cluster}", clock);
        return [await RequestSchemaAsync(db, ct)];
    }

    public async Task<OutgoingMessages> Handle(
        [SagaIdentityFrom(nameof(TenantRestoreSchemaPrepared.RestoreId))] TenantRestoreSchemaPrepared message, PlatformDbContext db, TimeProvider clock,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (Step != RestoreStep.Schema)
        {
            return [];
        }

        // The company goes read-only: its staff see the strip, its jobs wait, then the current database is frozen.
        var tenant = await db.Tenants.SingleAsync(t => t.Id == TenantId, ct);
        tenant.StartMaintenance(MaintenanceText);
        Advance(db, RestoreStep.Switch, $"LeaseCore обновил схему {CopyDatabase}; арендатор только для чтения на время переключения", clock);
        return [new TenantChanged(tenant.ToRecord()), new SwitchTenantRestore(Id).DelayedFor(TenantMove.Poll)];
    }

    public void Handle(
        [SagaIdentityFrom(nameof(TenantRestoreSchemaFailed.RestoreId))] TenantRestoreSchemaFailed message, PlatformDbContext db, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (Step == RestoreStep.Schema)
        {
            Fail(db, message.Error, clock);
        }
    }

    public async Task<OutgoingMessages> Handle(
        SwitchTenantRestore command, PlatformDbContext db, LogicalReplication replication, IOptions<BackupOptions> options, TimeProvider clock,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (Step != RestoreStep.Switch || Error is not null)
        {
            return [];
        }

        try
        {
            await replication.FreezeAsync(Cluster, Database, ct);
        }
        catch (NpgsqlException e)
        {
            Fail(db, e.Message, clock);
            return [];
        }

        Frozen = true;
        var tenant = await db.Tenants.SingleAsync(t => t.Id == TenantId, ct);
        tenant.Relocate(Cluster, CopyDatabase);
        tenant.EndMaintenance();
        UpdatedAt = clock.GetUtcNow();
        KeepUntil = UpdatedAt.AddDays(options.Value.KeepDays);
        Advance(db, RestoreStep.Done, $"Арендатор работает на копии на {Moment(At, clock.LocalTimeZone)} (база {CopyDatabase}); прежняя база {Database} только для чтения до {Day(KeepUntil.Value, clock.LocalTimeZone)}", clock);
        FinishedAt = UpdatedAt;
        return [new TenantChanged(tenant.ToRecord())];
    }

    public async Task<OutgoingMessages> Handle(RetryTenantRestore command, PlatformDbContext db, IClusterBackups backups, TimeProvider clock, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (Step is RestoreStep.Done or RestoreStep.Cancelled)
        {
            return [];
        }

        if (Step == RestoreStep.Recover)
        {
            // A failed recovery starts over: what it raised is removed first.
            await backups.CleanupAsync(Request, ct);
        }

        Error = null;
        Retries++;
        UpdatedAt = clock.GetUtcNow();
        db.Journal.Add(JournalEntry.Write(UpdatedAt, "platform", TenantId, "tenant.restore.retry", $"Повтор шага восстановления «{Title(Step)}»"));
        return Step switch
        {
            RestoreStep.Recover => [new CheckTenantRestore(Id)],
            RestoreStep.Schema => [await RequestSchemaAsync(db, ct)],
            _ => [new SwitchTenantRestore(Id)],
        };
    }

    /// <summary>
    /// Stops the restore before the catalog points at the copy: what the recovery raised and the copy are removed, the
    /// current database takes writes again, the company works as it did.
    /// </summary>
    public async Task<OutgoingMessages> Handle(
        CancelTenantRestore command, PlatformDbContext db, IClusterBackups backups, ClusterDatabases clusters, LogicalReplication replication,
        TimeProvider clock, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (Step is RestoreStep.Done or RestoreStep.Cancelled)
        {
            return [];
        }

        try
        {
            await backups.CleanupAsync(Request, ct);
            await clusters.DropAsync(Cluster, CopyDatabase, ct);
            if (Frozen)
            {
                await replication.UnfreezeAsync(Cluster, Database, ct);
                Frozen = false;
            }
        }
        catch (NpgsqlException e)
        {
            Fail(db, e.Message, clock);
            return [];
        }

        var tenant = await db.Tenants.SingleAsync(t => t.Id == TenantId, ct);
        var changed = tenant.Maintenance is not null;
        tenant.EndMaintenance();
        Error = null;
        Step = RestoreStep.Cancelled;
        UpdatedAt = clock.GetUtcNow();
        FinishedAt = UpdatedAt;
        db.Journal.Add(JournalEntry.Write(UpdatedAt, command.By, TenantId, "tenant.restore.cancelled", $"Восстановление на {Moment(At, clock.LocalTimeZone)} отменено, копия {CopyDatabase} удалена"));
        return changed ? [new TenantChanged(tenant.ToRecord())] : [];
    }

    public static string Title(RestoreStep step) => step switch
    {
        RestoreStep.Recover => "Копия на момент времени",
        RestoreStep.Schema => "Схема в LeaseCore",
        RestoreStep.Switch => "Переключение",
        RestoreStep.Done => "Готово",
        _ => "Отменено",
    };

    public static string Title(RestoreMode mode) => mode == RestoreMode.Beside ? "копией рядом" : "с заменой текущей";

    private async Task<TenantRestoreSchemaRequested> RequestSchemaAsync(PlatformDbContext db, CancellationToken ct)
    {
        var tenant = await db.Tenants.AsNoTracking().SingleAsync(t => t.Id == TenantId, ct);
        return new TenantRestoreSchemaRequested(Id, tenant.ToRecord(), CopyDatabase);
    }

    private void Advance(PlatformDbContext db, RestoreStep next, string done, TimeProvider clock)
    {
        UpdatedAt = clock.GetUtcNow();
        Error = null;
        Step = next;
        Progress = null;
        db.Journal.Add(JournalEntry.Write(UpdatedAt, "platform", TenantId, "tenant.restore", done));
    }

    private void Fail(PlatformDbContext db, string error, TimeProvider clock)
    {
        UpdatedAt = clock.GetUtcNow();
        Error = error.Length > 4000 ? error[..4000] : error;
        db.Journal.Add(JournalEntry.Write(UpdatedAt, "platform", TenantId, "tenant.restore.failed", $"Шаг восстановления «{Title(Step)}» не выполнен: {Error}"));
    }

    private static string Moment(DateTimeOffset at, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(at, zone).ToString("dd.MM.yyyy HH:mm", CultureInfo.InvariantCulture);

    internal static string Day(DateTimeOffset at, TimeZoneInfo zone) =>
        TimeZoneInfo.ConvertTime(at, zone).ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
}
