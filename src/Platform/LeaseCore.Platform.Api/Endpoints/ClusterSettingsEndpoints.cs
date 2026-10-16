using FluentValidation;
using LeaseCore.Platform.Api.Clusters;
using LeaseCore.Platform.Api.Domain;
using LeaseCore.Platform.Api.Persistence;
using LeaseCore.Platform.Api.Security;
using LeaseCore.SharedKernel.Errors;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Platform.Api.Endpoints;

/// <summary>A PostgreSQL setting of the «Параметры» tab (C2).</summary>
/// <param name="Group">Its group on the tab.</param>
/// <param name="Purpose">What it is for.</param>
/// <param name="Value">Its value now, in <paramref name="Unit"/>, as the server reports it.</param>
/// <param name="Display">The value for a person: <c>128 MB</c>.</param>
/// <param name="Default">The server's value when no one set it, for a person.</param>
/// <param name="NeedsRestart">A new value is taken on a restart of the server.</param>
/// <param name="PendingRestart">A value set waits for that restart.</param>
/// <param name="SetFromRegistry">The value an engineer set from the platform; <see langword="null"/> when no one did.</param>
public sealed record ClusterSettingDto(
    string Name, string Group, string Purpose, string Value, string Display, string? Unit, string Type, double? Min, double? Max,
    IReadOnlyList<string> Choices, string Default, bool NeedsRestart, bool PendingRestart, string? SetFromRegistry)
{
    internal static ClusterSettingDto From(PgSetting s, Cluster cluster)
    {
        var (group, purpose) = ClusterSettings.Allowed[s.Name];
        return new(
            s.Name, group, purpose, s.Value, s.Display, s.Unit, s.Type, s.Min, s.Max, s.Choices, ClusterSettings.Display(s.Default, s.Unit, s.Type),
            s.NeedsRestart, s.PendingRestart, cluster.Settings.GetValueOrDefault(s.Name));
    }
}

/// <summary>A company's database as the cluster's statistics show it.</summary>
public sealed record DatabaseLoadDto(
    string Database, string? TenantId, string? TenantName, long SizeBytes, int Connections, long Commits, long? DeadRows, long? LiveRows);

/// <summary>A heavy query of <c>pg_stat_statements</c>.</summary>
public sealed record StatementLoadDto(string Database, string Query, long Calls, double TotalMs, double MeanMs);

/// <summary>A recommendation (C2, «Рекомендации»): <paramref name="Setting"/> and <paramref name="Value"/> for «Применить», <paramref name="TenantId"/> for «Перенести».</summary>
public sealed record AdviceDto(string Code, AdviceLevel Level, string Title, string Detail, string? Setting, string? Value, string? TenantId);

/// <summary>The «Параметры» tab of a cluster (C2): its settings, its load and the recommendations.</summary>
/// <param name="Writer">How a new value reaches the server: <c>CloudNativePG</c> or <c>ALTER SYSTEM</c>.</param>
/// <param name="CacheHit">The share of pages read from the cache; <see langword="null"/> before there is enough to judge.</param>
/// <param name="Statements"><see langword="null"/>: <c>pg_stat_statements</c> is not installed.</param>
public sealed record ClusterTuningDto(
    string Writer, int Connections, int MaxConnections, double? CacheHit, long TempFiles, long TempBytes, DateTimeOffset? StatsSince,
    IReadOnlyList<ClusterSettingDto> Settings, IReadOnlyList<AdviceDto> Advice, IReadOnlyList<DatabaseLoadDto> Databases,
    IReadOnlyList<StatementLoadDto>? Statements);

/// <summary>A new value of a setting; <see langword="null"/> returns it to the server's default.</summary>
public sealed record SetClusterSettingRequest(string? Value);

public sealed class SetClusterSettingRequestValidator : AbstractValidator<SetClusterSettingRequest>
{
    public SetClusterSettingRequestValidator() => RuleFor(r => r.Value).MaximumLength(100);
}

/// <summary>
/// The PostgreSQL settings of a cluster and the recommendations on them (C2, «Параметры»; docs/operations.md). The values
/// are the server's own, read on every request; a setting changed here is recorded in the registry and the journal.
/// </summary>
[Tags("Clusters")]
public static class ClusterSettingsEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/clusters/{id}/settings")]
    [Authorize(Policy = PlatformPolicies.Read)]
    public static async Task<Ok<ClusterTuningDto>> Get(string id, PlatformDbContext db, ClusterTuning tuning, CancellationToken ct)
    {
        var cluster = await db.Clusters.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException($"Кластера {id} нет.");
        var tenants = await db.Tenants.AsNoTracking().Where(t => t.Cluster == id && t.Status != TenantStatus.Deleted)
            .Select(t => new TenantDatabase(t.Database, t.Id, t.Name)).ToListAsync(ct);
        var state = await Reach(id, () => tuning.ReadAsync(id, cluster.Tier == ClusterTier.Shared, cluster.DiskGb, tenants, ct));
        var s = state.Snapshot;
        return TypedResults.Ok(new ClusterTuningDto(
            state.Writer, s.Connections, s.MaxConnections, s.CacheHit, s.TempFiles, s.TempBytes, state.StatsSince,
            [.. state.Settings.Select(x => ClusterSettingDto.From(x, cluster)).OrderBy(x => x.Group).ThenBy(x => x.Name)],
            [.. state.Advice.Select(a => new AdviceDto(a.Code, a.Level, a.Title, a.Detail, a.Setting, a.Value, a.TenantId))],
            [.. s.Databases.Select(d => new DatabaseLoadDto(d.Database, d.TenantId, d.TenantName, d.SizeBytes, d.Connections, d.Commits, d.DeadRows, d.LiveRows))],
            s.Statements?.Select(q => new StatementLoadDto(q.Database, q.Query, q.Calls, q.TotalMs, q.MeanMs)).ToList()));
    }

    /// <summary>Sets a setting of the cluster (the «Применить» of a recommendation too), or returns it to the default.</summary>
    [WolverinePut("/api/clusters/{id}/settings/{name}")]
    [Authorize(Policy = PlatformPolicies.ManageClusters)]
    public static async Task<Ok<ClusterSettingDto>> Set(
        string id, string name, SetClusterSettingRequest request, PlatformDbContext db, ClusterTuning tuning, HttpContext http, TimeProvider clock,
        CancellationToken ct)
    {
        var cluster = await db.Clusters.SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw new NotFoundException($"Кластера {id} нет.");
        if (!ClusterSettings.Allowed.ContainsKey(name))
        {
            throw new DomainException($"Параметр {name} задаёт оператор или образ, из платформы его не меняют.");
        }

        var value = string.IsNullOrWhiteSpace(request.Value) ? null : request.Value;
        var setting = await Reach(id, () => tuning.SetAsync(id, name, value, ct));
        cluster.Set(name, value is null ? null : ClusterSettings.Normalize(setting, value));
        db.Journal.Add(JournalEntry.Write(
            clock.GetUtcNow(), http.Actor(), null, "cluster.setting",
            $"Кластер {id}: {name} = {(value is null ? "по умолчанию" : ClusterSettings.Normalize(setting, value))} ({tuning.Writer(id)})"
            + (setting.PendingRestart ? ", ждёт перезапуска" : string.Empty)));
        return TypedResults.Ok(ClusterSettingDto.From(setting, cluster));
    }

    /// <summary>A cluster that does not answer is the engineer's to see, not a failure of the platform.</summary>
    private static async Task<T> Reach<T>(string id, Func<Task<T>> read)
    {
        try
        {
            return await read();
        }
        catch (Exception e) when (e is NpgsqlException and not PostgresException or TimeoutException or InvalidOperationException)
        {
            throw new DomainException($"Кластер {id} не ответил: {e.Message}");
        }
    }
}
