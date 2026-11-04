using LeaseCore.Platform.Api.Backups;
using LeaseCore.Platform.Api.Domain;
using LeaseCore.Platform.Api.Persistence;
using LeaseCore.Platform.Api.Provisioning;
using LeaseCore.Platform.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using Wolverine;
using Wolverine.Persistence.Sagas;

namespace LeaseCore.Platform.Api.Clusters;

/// <summary>Where a move of a company's database to another cluster is.</summary>
public enum MoveStep
{
    /// <summary>The empty database on the target cluster.</summary>
    Database,

    /// <summary>LeaseCore creates the company's schema there.</summary>
    Schema,

    /// <summary>The logical replication copies the rows and follows the source.</summary>
    Copy,

    /// <summary>The company is read-only, the source is frozen, the target applies the last changes; then the switch.</summary>
    Switch,

    /// <summary>The company works on the target.</summary>
    Done,

    /// <summary>The move was stopped; the company stays where it was.</summary>
    Cancelled,
}

public sealed record StartTenantMove(string Id, string TenantId, string ToCluster, string By);

public sealed record CreateMoveDatabase(string Id);

public sealed record CheckMoveCopy(string Id);

public sealed record FreezeMoveSource(string Id);

public sealed record CheckMoveSwitch(string Id);

public sealed record RetryTenantMove(string Id);

public sealed record CancelTenantMove(string Id, string By);

/// <summary>
/// A company's database moves to another cluster (docs/operations.md, «Перенос между кластерами»), a Wolverine saga
/// kept with the catalog: the empty database on the target, its schema by LeaseCore (<see cref="TenantMoveSchemaRequested"/>),
/// the copy and the following by PostgreSQL's logical replication, then the switch: the company goes read-only, the
/// source is frozen, the target catches up, the sequences follow, the catalog points at the target and LeaseCore's
/// processes start again on it. Until the switch the company works as usual, and the move can be cancelled. A failed step
/// stops with its error; <see cref="RetryTenantMove"/> runs it again.
/// </summary>
public sealed class TenantMove : Saga
{
    /// <summary>Between the checks of the copy and of the switch.</summary>
    public static readonly TimeSpan Poll = TimeSpan.FromSeconds(2);

    /// <summary>The words LeaseCore shows the company's staff during the switch.</summary>
    public const string MaintenanceText = "Переносим базу компании на другой кластер. Изменения снова станут доступны через несколько минут.";

    public string Id { get; set; } = null!;

    public string TenantId { get; set; } = null!;

    public string FromCluster { get; set; } = null!;

    public string ToCluster { get; set; } = null!;

    /// <summary>The database's name, the same on both clusters.</summary>
    public string Database { get; set; } = null!;

    public MoveStep Step { get; set; }

    public string? Error { get; set; }

    public int Retries { get; set; }

    /// <summary>Tables copied and following, of <see cref="Tables"/>.</summary>
    public int Copied { get; set; }

    public int Tables { get; set; }

    /// <summary>The source's WAL position at the freeze: the target has to apply everything before it.</summary>
    public string? FrozenAt { get; set; }

    public string StartedBy { get; set; } = null!;

    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public DateTimeOffset? FinishedAt { get; set; }

    /// <summary>The source database, read-only after the switch, is dropped after it (<see cref="BackupOptions.KeepDays"/>).</summary>
    public DateTimeOffset? KeepUntil { get; set; }

    /// <summary>When the source database was dropped.</summary>
    public DateTimeOffset? PurgedAt { get; set; }

    public static async Task<(TenantMove, CreateMoveDatabase)> Start(StartTenantMove command, PlatformDbContext db, TimeProvider clock, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        var tenant = await db.Tenants.AsNoTracking().SingleAsync(t => t.Id == command.TenantId, ct);
        var now = clock.GetUtcNow();
        var move = new TenantMove
        {
            Id = command.Id,
            TenantId = command.TenantId,
            FromCluster = tenant.Cluster,
            ToCluster = command.ToCluster,
            Database = tenant.Database,
            Step = MoveStep.Database,
            StartedBy = command.By,
            StartedAt = now,
            UpdatedAt = now,
        };
        db.Journal.Add(JournalEntry.Write(now, command.By, tenant.Id, "tenant.move", $"Перенос базы {tenant.Database}: {tenant.Cluster} → {command.ToCluster}"));
        return (move, new CreateMoveDatabase(command.Id));
    }

    public async Task<TenantMoveSchemaRequested?> Handle(
        CreateMoveDatabase command, PlatformDbContext db, ClusterDatabases clusters, LogicalReplication replication, TimeProvider clock,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        try
        {
            var wal = await replication.WalLevelAsync(FromCluster, ct);
            if (wal != "logical")
            {
                throw new InvalidOperationException($"На кластере {FromCluster} wal_level = {wal}: для переноса нужен logical.");
            }

            await clusters.CreateAsync(ToCluster, Database, ct);
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException)
        {
            Fail(db, e.Message, clock);
            return null;
        }

        Advance(db, MoveStep.Schema, $"База {Database} создана на кластере {ToCluster}", clock);
        return await RequestSchemaAsync(db, ct);
    }

    public async Task<CheckMoveCopy?> Handle(
        [SagaIdentityFrom(nameof(TenantMoveSchemaPrepared.MoveId))] TenantMoveSchemaPrepared message, PlatformDbContext db,
        LogicalReplication replication, TimeProvider clock, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (Step != MoveStep.Schema)
        {
            return null;
        }

        Advance(db, MoveStep.Copy, $"LeaseCore создал схему в {Database} на кластере {ToCluster}", clock);
        return await ReplicateAsync(db, replication, clock, ct);
    }

    public void Handle(
        [SagaIdentityFrom(nameof(TenantMoveSchemaFailed.MoveId))] TenantMoveSchemaFailed message, PlatformDbContext db, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (Step == MoveStep.Schema)
        {
            Fail(db, message.Error, clock);
        }
    }

    public async Task<OutgoingMessages> Handle(CheckMoveCopy command, PlatformDbContext db, LogicalReplication replication, TimeProvider clock, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (Step != MoveStep.Copy || Error is not null)
        {
            return [];
        }

        ReplicationProgress progress;
        try
        {
            progress = await replication.ProgressAsync(ToCluster, Database, ct);
        }
        catch (NpgsqlException e)
        {
            Fail(db, e.Message, clock);
            return [];
        }

        (Copied, Tables, UpdatedAt) = (progress.Ready, progress.Total, clock.GetUtcNow());
        if (progress.Errors > 0)
        {
            Fail(db, $"Репликация сообщила об ошибках ({progress.Errors}): смотрите журнал PostgreSQL кластера {ToCluster}.", clock);
            return [];
        }

        if (!progress.Copied)
        {
            return [new CheckMoveCopy(Id).DelayedFor(Poll)];
        }

        // Every table is copied and follows the source: the company goes read-only for the switch.
        var tenant = await db.Tenants.SingleAsync(t => t.Id == TenantId, ct);
        tenant.StartMaintenance(MaintenanceText);
        Advance(db, MoveStep.Switch, $"Скопировано таблиц: {progress.Total}; арендатор только для чтения на время переключения", clock);
        return [new TenantChanged(tenant.ToRecord()), new FreezeMoveSource(Id).DelayedFor(Poll)];
    }

    public async Task<OutgoingMessages> Handle(FreezeMoveSource command, PlatformDbContext db, LogicalReplication replication, TimeProvider clock, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (Step != MoveStep.Switch || Error is not null)
        {
            return [];
        }

        try
        {
            FrozenAt = await replication.FreezeAsync(FromCluster, Database, ct);
        }
        catch (NpgsqlException e)
        {
            Fail(db, e.Message, clock);
            return [];
        }

        UpdatedAt = clock.GetUtcNow();
        return [new CheckMoveSwitch(Id)];
    }

    public async Task<OutgoingMessages> Handle(
        CheckMoveSwitch command, PlatformDbContext db, LogicalReplication replication, IOptions<BackupOptions> options, TimeProvider clock, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (Step != MoveStep.Switch || Error is not null || FrozenAt is null)
        {
            return [];
        }

        int sequences;
        try
        {
            if (!await replication.CaughtUpAsync(FromCluster, Database, FrozenAt, ct))
            {
                return [new CheckMoveSwitch(Id).DelayedFor(Poll)];
            }

            sequences = await replication.CopySequencesAsync(FromCluster, ToCluster, Database, ct);
            await replication.DropAsync(FromCluster, ToCluster, Database, ct);
        }
        catch (NpgsqlException e)
        {
            Fail(db, e.Message, clock);
            return [];
        }

        var tenant = await db.Tenants.SingleAsync(t => t.Id == TenantId, ct);
        tenant.Relocate(ToCluster, Database);
        tenant.EndMaintenance();
        KeepUntil = clock.GetUtcNow().AddDays(options.Value.KeepDays);
        Advance(
            db, MoveStep.Done,
            $"Арендатор работает на кластере {ToCluster}; последовательностей перенесено: {sequences}; старая база на {FromCluster} только для чтения до {TenantRestore.Day(KeepUntil.Value, clock.LocalTimeZone)}",
            clock);
        FinishedAt = UpdatedAt;
        return [new TenantChanged(tenant.ToRecord())];
    }

    public async Task<OutgoingMessages> Handle(RetryTenantMove command, PlatformDbContext db, LogicalReplication replication, TimeProvider clock, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (Step is MoveStep.Done or MoveStep.Cancelled)
        {
            return [];
        }

        Error = null;
        Retries++;
        UpdatedAt = clock.GetUtcNow();
        db.Journal.Add(JournalEntry.Write(UpdatedAt, "platform", TenantId, "tenant.move.retry", $"Повтор шага переноса «{Title(Step)}»"));
        return Step switch
        {
            MoveStep.Database => [new CreateMoveDatabase(Id)],
            MoveStep.Schema => [await RequestSchemaAsync(db, ct)],
            MoveStep.Copy => [await ReplicateAsync(db, replication, clock, ct)],
            _ => FrozenAt is null ? [new FreezeMoveSource(Id)] : [new CheckMoveSwitch(Id)],
        };
    }

    /// <summary>
    /// Stops the move before the catalog points at the target: the replication is dropped, the source takes writes again,
    /// the target database is removed, the company works where it was.
    /// </summary>
    public async Task<OutgoingMessages> Handle(
        CancelTenantMove command, PlatformDbContext db, ClusterDatabases clusters, LogicalReplication replication, TimeProvider clock, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        if (Step is MoveStep.Done or MoveStep.Cancelled)
        {
            return [];
        }

        try
        {
            if (Step >= MoveStep.Copy)
            {
                await replication.DropAsync(FromCluster, ToCluster, Database, ct);
            }

            if (FrozenAt is not null)
            {
                await replication.UnfreezeAsync(FromCluster, Database, ct);
            }

            await clusters.DropAsync(ToCluster, Database, ct);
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
        Step = MoveStep.Cancelled;
        UpdatedAt = clock.GetUtcNow();
        FinishedAt = UpdatedAt;
        db.Journal.Add(JournalEntry.Write(UpdatedAt, command.By, TenantId, "tenant.move.cancelled", $"Перенос на кластер {ToCluster} отменён, арендатор остался на {FromCluster}"));
        return changed ? [new TenantChanged(tenant.ToRecord())] : [];
    }

    public static string Title(MoveStep step) => step switch
    {
        MoveStep.Database => "База на новом кластере",
        MoveStep.Schema => "Схема в LeaseCore",
        MoveStep.Copy => "Копирование данных",
        MoveStep.Switch => "Переключение",
        MoveStep.Done => "Готово",
        _ => "Отменён",
    };

    private async Task<TenantMoveSchemaRequested> RequestSchemaAsync(PlatformDbContext db, CancellationToken ct)
    {
        var tenant = await db.Tenants.AsNoTracking().SingleAsync(t => t.Id == TenantId, ct);
        return new TenantMoveSchemaRequested(Id, tenant.ToRecord(), ToCluster, Database);
    }

    private async Task<CheckMoveCopy> ReplicateAsync(PlatformDbContext db, LogicalReplication replication, TimeProvider clock, CancellationToken ct)
    {
        try
        {
            await replication.PublishAsync(FromCluster, ToCluster, Database, ct);
            await replication.SubscribeAsync(FromCluster, ToCluster, Database, ct);
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException)
        {
            Fail(db, e.Message, clock);
        }

        return new CheckMoveCopy(Id);
    }

    private void Advance(PlatformDbContext db, MoveStep next, string done, TimeProvider clock)
    {
        UpdatedAt = clock.GetUtcNow();
        Error = null;
        Step = next;
        db.Journal.Add(JournalEntry.Write(UpdatedAt, "platform", TenantId, "tenant.move", done));
    }

    private void Fail(PlatformDbContext db, string error, TimeProvider clock)
    {
        UpdatedAt = clock.GetUtcNow();
        Error = error.Length > 4000 ? error[..4000] : error;
        db.Journal.Add(JournalEntry.Write(UpdatedAt, "platform", TenantId, "tenant.move.failed", $"Шаг переноса «{Title(Step)}» не выполнен: {Error}"));
    }
}
