using LeaseCore.Platform.Api.Backups;
using LeaseCore.Platform.Api.Clusters;
using LeaseCore.Platform.Api.Domain;
using LeaseCore.Platform.Api.Persistence;
using LeaseCore.Platform.Api.Security;
using LeaseCore.SharedKernel.Errors;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Wolverine;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Platform.Api.Endpoints;

/// <summary>
/// The backups of the clusters (C2) and the restores of companies at a moment (T5, W7), docs/operations.md. The state of
/// the backups is asked of Kubernetes on every read; a cluster without CloudNativePG says it has none.
/// </summary>
[Tags("Backups")]
public static class BackupEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/clusters/{id}/backups")]
    [Authorize(Policy = PlatformPolicies.Read)]
    public static async Task<Results<Ok<ClusterBackupsDto>, NotFound>> Cluster(
        string id, PlatformDbContext db, IClusterBackups backups, TimeProvider clock, CancellationToken ct)
    {
        if (!await db.Clusters.AnyAsync(c => c.Id == id, ct))
        {
            return TypedResults.NotFound();
        }

        var restores = await db.Restores.AsNoTracking().Where(r => r.Cluster == id).OrderByDescending(r => r.StartedAt).Take(20).ToListAsync(ct);
        return TypedResults.Ok(ClusterBackupsDto.From(id, await StateAsync(backups, id, ct), clock.GetUtcNow(), restores));
    }

    /// <summary>A full copy of the cluster now, beside the nightly one.</summary>
    [WolverinePost("/api/clusters/{id}/backups")]
    [Authorize(Policy = PlatformPolicies.ManageClusters)]
    public static async Task<Accepted<BackupDto>> BackupNow(
        string id, PlatformDbContext db, IClusterBackups backups, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        if (!await db.Clusters.AnyAsync(c => c.Id == id, ct))
        {
            throw new NotFoundException($"Кластера {id} нет.");
        }

        if (!backups.IsConfigured(id))
        {
            throw new DomainException($"У кластера {id} нет резервных копий: их ведёт CloudNativePG в Kubernetes.");
        }

        var name = await backups.BackupNowAsync(id, ct);
        var now = clock.GetUtcNow();
        db.Journal.Add(JournalEntry.Write(now, http.Actor(), null, "cluster.backup", $"Полная копия кластера {id} по кнопке: {name}"));
        return TypedResults.Accepted($"/api/clusters/{id}/backups", new BackupDto(name, "pending", now, null, false, null));
    }

    /// <summary>The backups that hold the company's database and its restores (T5).</summary>
    [NonTransactional]
    [WolverineGet("/api/tenants/{id}/backups")]
    [Authorize(Policy = PlatformPolicies.Read)]
    public static async Task<Ok<ClusterBackupsDto>> Tenant(string id, PlatformDbContext db, IClusterBackups backups, TimeProvider clock, CancellationToken ct)
    {
        var tenant = await TenantEndpoints.TenantAsync(db, id, ct);
        var restores = await db.Restores.AsNoTracking().Where(r => r.TenantId == id).OrderByDescending(r => r.StartedAt).Take(20).ToListAsync(ct);
        return TypedResults.Ok(ClusterBackupsDto.From(tenant.Cluster, await StateAsync(backups, tenant.Cluster, ct), clock.GetUtcNow(), restores));
    }

    /// <summary>Restores the company's database as it was at a moment (W7, docs/operations.md «Восстановление на момент времени»).</summary>
    [WolverinePost("/api/tenants/{id}/restore")]
    [Authorize(Policy = PlatformPolicies.ManageClusters)]
    public static async Task<(Accepted<RestoreDto>, OutgoingMessages)> Restore(
        string id, RestoreTenantRequest request, PlatformDbContext db, IClusterBackups backups, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        var tenant = await TenantEndpoints.TenantAsync(db, id, ct);
        if (tenant.Status is TenantStatus.Provisioning or TenantStatus.Deleted)
        {
            throw new DomainException("Восстановить можно только подготовленного арендатора.");
        }

        if (await db.Restores.AnyAsync(r => r.TenantId == id && r.Step != RestoreStep.Done && r.Step != RestoreStep.Cancelled, ct))
        {
            throw new ConflictException("Арендатор уже восстанавливается.");
        }

        if (await db.Moves.AnyAsync(m => m.TenantId == id && m.Step != MoveStep.Done && m.Step != MoveStep.Cancelled, ct))
        {
            throw new ConflictException("Арендатор переносится на другой кластер: восстановите его после переноса.");
        }

        var now = clock.GetUtcNow();
        var state = await StateAsync(backups, tenant.Cluster, ct);
        if (!state.Configured)
        {
            throw new DomainException(state.Error ?? $"У кластера {tenant.Cluster} нет резервных копий.");
        }

        if (!state.Reaches(request.At, now))
        {
            throw new DomainException(state.FirstPoint is { } first
                ? $"Момент вне окна восстановления: доступно с {first.ToOffset(clock.LocalTimeZone.GetUtcOffset(first)):dd.MM.yyyy HH:mm} до сейчас."
                : "Полной копии кластера ещё нет: восстанавливать не из чего.");
        }

        var number = await db.Restores.CountAsync(r => r.TenantId == id, ct) + 1;
        var restoreId = $"{id}-{number}";
        var by = http.Actor();
        var restore = new TenantRestore
        {
            Id = restoreId,
            TenantId = id,
            Cluster = tenant.Cluster,
            Database = tenant.Database,
            CopyDatabase = "",
            At = request.At.ToUniversalTime(),
            Mode = request.Mode,
            Reason = request.Reason.Trim(),
            Step = RestoreStep.Recover,
            StartedAt = now,
            UpdatedAt = now,
            StartedBy = by,
        };
        return (TypedResults.Accepted($"/api/tenants/{id}/backups", RestoreDto.From(restore)),
            [new StartTenantRestore(restoreId, id, restore.At, request.Mode, restore.Reason, by)]);
    }

    /// <summary>The retry button of a failed step of the restore.</summary>
    [WolverinePost("/api/tenants/{id}/restore/retry")]
    [Authorize(Policy = PlatformPolicies.ManageClusters)]
    public static async Task<(Accepted, OutgoingMessages)> RetryRestore(string id, PlatformDbContext db, CancellationToken ct)
    {
        var restore = await ActiveAsync(db, id, ct);
        if (restore.Error is null)
        {
            throw new ConflictException("Шаг восстановления ещё выполняется.");
        }

        return (TypedResults.Accepted($"/api/tenants/{id}/backups"), [new RetryTenantRestore(restore.Id)]);
    }

    /// <summary>Stops the restore before the switch: the copy is removed, the company stays as it was.</summary>
    [WolverinePost("/api/tenants/{id}/restore/cancel")]
    [Authorize(Policy = PlatformPolicies.ManageClusters)]
    public static async Task<(Accepted, OutgoingMessages)> CancelRestore(string id, PlatformDbContext db, HttpContext http, CancellationToken ct)
    {
        var restore = await ActiveAsync(db, id, ct);
        if (restore.Frozen)
        {
            throw new ConflictException("Арендатор уже переключается на копию: отменить нельзя.");
        }

        return (TypedResults.Accepted($"/api/tenants/{id}/backups"), [new CancelTenantRestore(restore.Id, http.Actor())]);
    }

    private static async Task<ClusterBackupState> StateAsync(IClusterBackups backups, string cluster, CancellationToken ct)
    {
        // Kubernetes answers within a few seconds or the card shows it did not.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            return await backups.StateAsync(cluster, timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return ClusterBackupState.NotConfigured("Kubernetes не ответил за 5 с.");
        }
    }

    private static async Task<TenantRestore> ActiveAsync(PlatformDbContext db, string id, CancellationToken ct) =>
        await db.Restores.AsNoTracking().Where(r => r.TenantId == id && r.Step != RestoreStep.Done && r.Step != RestoreStep.Cancelled)
            .OrderByDescending(r => r.StartedAt).FirstOrDefaultAsync(ct)
        ?? throw new NotFoundException($"Арендатор {id} не восстанавливается.");
}
