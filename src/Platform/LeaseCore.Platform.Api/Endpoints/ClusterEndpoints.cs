using LeaseCore.Platform.Api.Backups;
using LeaseCore.Platform.Api.Clusters;
using LeaseCore.Platform.Api.Domain;
using LeaseCore.Platform.Api.Persistence;
using LeaseCore.Platform.Api.Provisioning;
using LeaseCore.Platform.Api.Security;
using LeaseCore.Platform.Contracts;
using LeaseCore.SharedKernel.Errors;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Wolverine;
using Wolverine.Attributes;
using Wolverine.Http;
using DataSites = LeaseCore.Infrastructure.Tenancy.DataSites;
using StorageSite = LeaseCore.Infrastructure.Tenancy.StorageSite;

namespace LeaseCore.Platform.Api.Endpoints;

/// <summary>
/// The registry of the database clusters (C1, C2) and the moves of companies between them (docs/operations.md). The
/// state of a cluster is asked of it on every read, with a short timeout: a cluster that does not answer is shown so.
/// </summary>
[Tags("Clusters")]
public static class ClusterEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/clusters")]
    [Authorize(Policy = PlatformPolicies.Read)]
    public static async Task<Ok<List<ClusterRowDto>>> List(PlatformDbContext db, ClusterProbe probe, ClusterConnections connections, CancellationToken ct)
    {
        var clusters = await db.Clusters.AsNoTracking().OrderBy(c => c.Tier).ThenBy(c => c.Id).ToListAsync(ct);
        var tenants = await db.Tenants.AsNoTracking().Where(t => t.Status != TenantStatus.Deleted).Select(t => new { t.Cluster, t.Database }).ToListAsync(ct);
        var databases = tenants.GroupBy(t => t.Cluster).ToDictionary(g => g.Key, g => g.Select(t => t.Database).ToList());
        var counts = databases.ToDictionary(d => d.Key, d => d.Value.Count);
        var next = ClusterPlacement.Choose(clusters, counts);
        var states = await Task.WhenAll(clusters.Select(c => probe.ProbeAsync(c.Id, databases.GetValueOrDefault(c.Id) ?? [], ct)));
        return TypedResults.Ok(clusters.Select((c, i) => Row(c, counts.GetValueOrDefault(c.Id), next?.Id == c.Id, states[i], connections)).ToList());
    }

    [NonTransactional]
    [WolverineGet("/api/clusters/{id}")]
    [Authorize(Policy = PlatformPolicies.Read)]
    public static async Task<Results<Ok<ClusterCardDto>, NotFound>> Get(string id, PlatformDbContext db, ClusterProbe probe, ClusterConnections connections, CancellationToken ct)
    {
        var clusters = await db.Clusters.AsNoTracking().ToListAsync(ct);
        if (clusters.SingleOrDefault(c => c.Id == id) is not { } cluster)
        {
            return TypedResults.NotFound();
        }

        var tenants = await db.Tenants.AsNoTracking().Where(t => t.Status != TenantStatus.Deleted).ToListAsync(ct);
        var counts = tenants.GroupBy(t => t.Cluster).ToDictionary(g => g.Key, g => g.Count());
        var here = tenants.Where(t => t.Cluster == id).OrderBy(t => t.Name).ToList();
        var moves = await db.Moves.AsNoTracking().Where(m => m.FromCluster == id || m.ToCluster == id)
            .OrderByDescending(m => m.StartedAt).Take(20).ToListAsync(ct);

        // The databases of the companies on it, and the sources of the moves away from it that are kept read-only.
        var state = await probe.ProbeAsync(id, [.. here.Select(t => t.Database), .. moves.Where(m => m.FromCluster == id && m.Step == MoveStep.Done && m.PurgedAt == null).Select(m => m.Database)], ct);
        var stats = state.Databases.ToDictionary(d => d.Database);
        var databases = here.Select(t => (Tenant: t, Stats: stats.GetValueOrDefault(t.Database)))
            .Select(x => new ClusterDatabaseDto(
                x.Tenant.Id, x.Tenant.Name, x.Tenant.Status, x.Tenant.Database, x.Stats?.SizeBytes, x.Stats?.Connections, x.Stats?.ReadOnly ?? false,
                x.Tenant.Maintenance))
            .ToList();
        var next = ClusterPlacement.Choose(clusters, counts);
        return TypedResults.Ok(new ClusterCardDto(
            Row(cluster, here.Count, next?.Id == id, state, connections), databases, [.. moves.Select(MoveDto.From)]));
    }

    [WolverinePost("/api/clusters")]
    [Authorize(Policy = PlatformPolicies.ManageClusters)]
    public static async Task<Created<ClusterRowDto>> Create(
        CreateClusterRequest request, PlatformDbContext db, ClusterProbe probe, ClusterConnections connections, HttpContext http, TimeProvider clock,
        CancellationToken ct)
    {
        if (await db.Clusters.AnyAsync(c => c.Id == request.Id, ct))
        {
            throw new ConflictException($"Кластер {request.Id} уже есть.");
        }

        var now = clock.GetUtcNow();
        var cluster = Cluster.Register(
            request.Id, request.Name, request.Tier, request.Location, request.DiskGb, request.MaxDatabases, request.AcceptsTenants, request.Note, now, http.Actor());
        string? entered = null;
        if (!string.IsNullOrWhiteSpace(request.ConnectionString))
        {
            (var sealedConnection, var display, entered) = await EnteredConnection.SealAsync(connections, request.ConnectionString, ct);
            cluster.Connect(sealedConnection, display);
        }

        cluster.UsePooler(request.Pooler);
        db.Clusters.Add(cluster);
        db.Journal.Add(JournalEntry.Write(
            now, http.Actor(), null, "cluster.created",
            $"Кластер {cluster.Id} «{cluster.Name}»: {Cluster.Title(cluster.Tier)}, до {cluster.MaxDatabases} баз"
            + (cluster.ConnectionDisplay is { } to ? $", подключение {to}" : string.Empty)
            + (cluster.Pooler is { } pooler ? $", пул {pooler}" : string.Empty)));

        // The catalog commits after the response: the probe and the next requests take the entered connection from memory.
        connections.Remember(cluster.Id, entered);
        var state = await probe.ProbeAsync(cluster.Id, [], ct);
        return TypedResults.Created($"/api/clusters/{cluster.Id}", Row(cluster, 0, false, state, connections));
    }

    /// <summary>
    /// A new connection string of the cluster in the registry, or back to the configuration's. The companies on it get
    /// their record again: LeaseCore reconnects to their databases.
    /// </summary>
    [WolverinePut("/api/clusters/{id}/connection")]
    [Authorize(Policy = PlatformPolicies.ManageClusters)]
    public static async Task<(Ok<ClusterRowDto>, OutgoingMessages)> Connect(
        string id, ConnectClusterRequest request, PlatformDbContext db, ClusterProbe probe, ClusterConnections connections, HttpContext http,
        TimeProvider clock, CancellationToken ct)
    {
        var cluster = await db.Clusters.SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException($"Кластера {id} нет.");
        string? entered = null;
        if (string.IsNullOrWhiteSpace(request.ConnectionString))
        {
            cluster.Connect(null, null);
        }
        else
        {
            (var sealedConnection, var display, entered) = await EnteredConnection.SealAsync(connections, request.ConnectionString, ct);
            cluster.Connect(sealedConnection, display);
        }

        cluster.UsePooler(request.Pooler);
        db.Journal.Add(JournalEntry.Write(
            clock.GetUtcNow(), http.Actor(), null, "cluster.connection",
            (cluster.ConnectionDisplay is { } to ? $"Кластер {id}: подключение {to}" : $"Кластер {id}: подключение из конфигурации")
            + (cluster.Pooler is { } pooler ? $", пул {pooler}" : ", пул из конфигурации")));
        connections.Remember(id, entered);

        var tenants = await db.Tenants.Where(t => t.Cluster == id && t.Status != TenantStatus.Deleted).ToListAsync(ct);
        var changed = new OutgoingMessages();
        changed.AddRange(tenants.Select(t => new TenantChanged(t.ToRecord())));
        var state = await probe.ProbeAsync(id, [.. tenants.Select(t => t.Database)], ct);
        return (TypedResults.Ok(Row(cluster, tenants.Count, false, state, connections)), changed);
    }

    /// <summary>
    /// The places of the companies' files and search on the cluster (docs/operations.md, «Места данных»): an S3 storage and
    /// an Elasticsearch of its own, sealed in the registry, or back to the configuration's (empty). Only an empty cluster.
    /// </summary>
    [WolverinePut("/api/clusters/{id}/sites")]
    [Authorize(Policy = PlatformPolicies.ManageClusters)]
    public static async Task<Ok<ClusterRowDto>> UseSites(
        string id, ClusterSitesRequest request, PlatformDbContext db, ClusterProbe probe, ClusterConnections connections, HttpContext http,
        TimeProvider clock, CancellationToken ct)
    {
        var cluster = await db.Clusters.SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException($"Кластера {id} нет.");
        var databases = await db.Tenants.CountAsync(t => t.Cluster == id && t.Status != TenantStatus.Deleted, ct)
            + await db.Moves.CountAsync(m => m.ToCluster == id && m.Step != MoveStep.Done && m.Step != MoveStep.Cancelled, ct);
        (string, string)? storage = null;
        (string, string)? search = null;
        if (!string.IsNullOrWhiteSpace(request.Storage) || !string.IsNullOrWhiteSpace(request.Search))
        {
            var key = connections.Key
                ?? throw new DomainException($"У платформы не задан ключ {ClusterSecrets.KeySetting}: места данных негде хранить, задайте их в конфигурации.");
            try
            {
                storage = string.IsNullOrWhiteSpace(request.Storage) ? null : (ClusterSecrets.Seal(request.Storage.Trim(), key), StorageSite.Parse(request.Storage.Trim()).Display);
                search = string.IsNullOrWhiteSpace(request.Search) ? null : (ClusterSecrets.Seal(request.Search.Trim(), key), DataSites.SearchDisplay(request.Search));
            }
            catch (FormatException e)
            {
                throw new DomainException(e.Message);
            }
        }

        cluster.UseSites(databases, storage, search);
        db.Journal.Add(JournalEntry.Write(
            clock.GetUtcNow(), http.Actor(), null, "cluster.sites",
            $"Кластер {id}: файлы {cluster.StorageDisplay ?? "из конфигурации"}, поиск {cluster.SearchDisplay ?? "из конфигурации"}"));
        return TypedResults.Ok(Row(cluster, 0, false, await probe.ProbeAsync(id, [], ct), connections));
    }

    /// <summary>Takes an empty cluster out of the registry: no company's database on it, no move or restore through it.</summary>
    [WolverineDelete("/api/clusters/{id}")]
    [Authorize(Policy = PlatformPolicies.ManageClusters)]
    public static async Task<NoContent> Delete(
        string id, PlatformDbContext db, ClusterConnections connections, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        var cluster = await db.Clusters.SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException($"Кластера {id} нет.");
        var databases = await db.Tenants.CountAsync(t => t.Cluster == id, ct);
        var moves = await db.Moves.CountAsync(m => (m.FromCluster == id || m.ToCluster == id) && m.Step != MoveStep.Done && m.Step != MoveStep.Cancelled, ct);
        var restores = await db.Restores.CountAsync(r => r.Cluster == id && r.Step != Backups.RestoreStep.Done && r.Step != Backups.RestoreStep.Cancelled, ct);
        cluster.EnsureRemovable(databases, moves, restores);
        db.Clusters.Remove(cluster);
        db.Journal.Add(JournalEntry.Write(clock.GetUtcNow(), http.Actor(), null, "cluster.deleted", $"Кластер {id} «{cluster.Name}» удалён из реестра"));
        connections.Remember(id, null);
        return TypedResults.NoContent();
    }

    [WolverinePut("/api/clusters/{id}")]
    [Authorize(Policy = PlatformPolicies.ManageClusters)]
    public static async Task<Ok<ClusterRowDto>> Update(
        string id, UpdateClusterRequest request, PlatformDbContext db, ClusterProbe probe, ClusterConnections connections, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        var cluster = await db.Clusters.SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException($"Кластера {id} нет.");
        var databases = await db.Tenants.Where(t => t.Cluster == id && t.Status != TenantStatus.Deleted).Select(t => t.Database).ToListAsync(ct);
        if (request.MaxDatabases < databases.Count)
        {
            throw new DomainException($"На кластере уже {databases.Count} баз: меньше не поставить.");
        }

        cluster.Update(request.Name, request.Tier, request.Location, request.DiskGb, request.MaxDatabases, request.AcceptsTenants, request.Note);
        db.Journal.Add(JournalEntry.Write(
            clock.GetUtcNow(), http.Actor(), null, "cluster.changed",
            $"Кластер {cluster.Id}: {Cluster.Title(cluster.Tier)}, до {cluster.MaxDatabases} баз, новые компании {(cluster.AcceptsTenants ? "принимает" : "не принимает")}"));
        return TypedResults.Ok(Row(cluster, databases.Count, false, await probe.ProbeAsync(id, databases, ct), connections));
    }

    /// <summary>Moves the company's database to another cluster (docs/operations.md, «Перенос между кластерами»).</summary>
    [WolverinePost("/api/tenants/{id}/move")]
    [Authorize(Policy = PlatformPolicies.ManageClusters)]
    public static async Task<(Accepted<MoveDto>, OutgoingMessages)> Move(
        string id, MoveTenantRequest request, PlatformDbContext db, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        var tenant = await TenantEndpoints.TenantAsync(db, id, ct);
        if (tenant.Status is TenantStatus.Provisioning)
        {
            throw new DomainException("Арендатор ещё готовится: перенесите его после подготовки.");
        }

        if (await db.Moves.AnyAsync(m => m.TenantId == id && m.Step != MoveStep.Done && m.Step != MoveStep.Cancelled, ct))
        {
            throw new ConflictException("Арендатор уже переносится.");
        }

        if (await db.Restores.AnyAsync(r => r.TenantId == id && r.Step != Backups.RestoreStep.Done && r.Step != Backups.RestoreStep.Cancelled, ct))
        {
            throw new ConflictException("Арендатор восстанавливается из копии: перенесите его после восстановления.");
        }

        if (request.Cluster == tenant.Cluster)
        {
            throw new DomainException($"Арендатор уже на кластере {tenant.Cluster}.");
        }

        var target = await db.Clusters.AsNoTracking().SingleOrDefaultAsync(c => c.Id == request.Cluster, ct)
            ?? throw new NotFoundException($"Кластера {request.Cluster} нет.");
        var onTarget = await db.Tenants.CountAsync(t => t.Cluster == target.Id && t.Status != TenantStatus.Deleted, ct);
        if (onTarget >= target.MaxDatabases)
        {
            throw new DomainException($"На кластере {target.Id} нет места: {onTarget} из {target.MaxDatabases} баз.");
        }

        var number = await db.Moves.CountAsync(m => m.TenantId == id, ct) + 1;
        var now = clock.GetUtcNow();
        var move = new TenantMove
        {
            Id = $"{id}-{number}",
            TenantId = id,
            FromCluster = tenant.Cluster,
            ToCluster = target.Id,
            Database = tenant.Database,
            Step = MoveStep.Database,
            StartedAt = now,
            UpdatedAt = now,
            StartedBy = http.Actor(),
        };
        return (TypedResults.Accepted($"/api/tenants/{id}", MoveDto.From(move)), [new StartTenantMove(move.Id, id, target.Id, http.Actor())]);
    }

    /// <summary>The retry button of a failed step of the move.</summary>
    [WolverinePost("/api/tenants/{id}/move/retry")]
    [Authorize(Policy = PlatformPolicies.ManageClusters)]
    public static async Task<(Accepted, OutgoingMessages)> RetryMove(string id, PlatformDbContext db, CancellationToken ct)
    {
        var move = await ActiveMoveAsync(db, id, ct);
        if (move.Error is null)
        {
            throw new ConflictException("Шаг переноса ещё выполняется.");
        }

        return (TypedResults.Accepted($"/api/tenants/{id}"), [new RetryTenantMove(move.Id)]);
    }

    /// <summary>Stops the move: the company stays on its cluster.</summary>
    [WolverinePost("/api/tenants/{id}/move/cancel")]
    [Authorize(Policy = PlatformPolicies.ManageClusters)]
    public static async Task<(Accepted, OutgoingMessages)> CancelMove(string id, PlatformDbContext db, HttpContext http, CancellationToken ct)
    {
        var move = await ActiveMoveAsync(db, id, ct);
        return (TypedResults.Accepted($"/api/tenants/{id}"), [new CancelTenantMove(move.Id, http.Actor())]);
    }

    /// <summary>Drops the read-only source database of a finished move now, before its keeping ends.</summary>
    [WolverineDelete("/api/tenants/{id}/moves/{moveId}/source")]
    [Authorize(Policy = PlatformPolicies.ManageClusters)]
    public static async Task<(Ok<MoveDto>, OutgoingMessages)> PurgeMoveSource(
        string id, string moveId, PlatformDbContext db, ClusterDatabases clusters, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        var move = await db.Moves.SingleOrDefaultAsync(m => m.Id == moveId && m.TenantId == id, ct) ?? throw new NotFoundException($"Переноса {moveId} нет.");
        if (move.Step != MoveStep.Done)
        {
            throw new DomainException("Старая база остаётся только после завершённого переноса.");
        }

        if (move.PurgedAt is not null)
        {
            throw new ConflictException($"Старая база {move.Database} на кластере {move.FromCluster} уже удалена.");
        }

        var used = await Leftovers.UsedAsync(db, ct);
        var cleanups = new OutgoingMessages();
        if (!await Leftovers.DropMoveSourceAsync(db, clusters, move, used, http.Actor(), "удалена вручную", clock.GetUtcNow(), cleanups, ct))
        {
            throw new DomainException($"Кластер {move.FromCluster} не ответил: попробуйте позже.");
        }

        return (TypedResults.Ok(MoveDto.From(move)), cleanups);
    }

    private static async Task<TenantMove> ActiveMoveAsync(PlatformDbContext db, string id, CancellationToken ct) =>
        await db.Moves.AsNoTracking().Where(m => m.TenantId == id && m.Step != MoveStep.Done && m.Step != MoveStep.Cancelled)
            .OrderByDescending(m => m.StartedAt).FirstOrDefaultAsync(ct)
        ?? throw new NotFoundException($"Арендатор {id} не переносится.");

    private static ClusterRowDto Row(Cluster c, int databases, bool next, ClusterState state, ClusterConnections connections) => new(
        c.Id, c.Name, c.Tier, c.Location, c.DiskGb, c.MaxDatabases, c.AcceptsTenants, c.Note, databases, next, ClusterHealthDto.From(state),
        c.ConnectionDisplay, c.Pooler ?? connections.ConfiguredPooler(c.Id), c.Pooler is not null,
        c.StorageDisplay ?? connections.ConfiguredSites(c.Id).Storage, c.StorageDisplay is not null,
        c.SearchDisplay ?? connections.ConfiguredSites(c.Id).Search, c.SearchDisplay is not null);
}
