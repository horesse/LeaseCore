using System.Globalization;

namespace LeaseCore.Platform.Api.Clusters;

/// <summary>How urgent a recommendation is.</summary>
public enum AdviceLevel
{
    /// <summary>Worth knowing: a candidate to move, a slow query.</summary>
    Info,

    /// <summary>The server works worse than it could.</summary>
    Warning,

    /// <summary>The server is about to refuse work: no free sessions, no disk.</summary>
    Critical,
}

/// <summary>A recommendation of the «Параметры» tab (C2).</summary>
/// <param name="Code">What it is about, for the interface and the tests: <c>connections</c>, <c>cache</c>, <c>move</c>…</param>
/// <param name="Title">One line.</param>
/// <param name="Detail">What the platform saw and why it suggests this.</param>
/// <param name="Setting">The setting «Применить» changes; <see langword="null"/> when there is none.</param>
/// <param name="Value">The value it sets.</param>
/// <param name="TenantId">The company to move away, for the link to its move.</param>
public sealed record Advice(string Code, AdviceLevel Level, string Title, string Detail, string? Setting = null, string? Value = null, string? TenantId = null);

/// <summary>A company's database as the statistics of its cluster show it.</summary>
/// <param name="Commits">Committed transactions since the statistics were reset: how busy it is.</param>
/// <param name="DeadRows">Dead rows of its tables, waiting for a VACUUM; <see langword="null"/> when the platform did not look.</param>
public sealed record DatabaseLoad(
    string Database, string? TenantId, string? TenantName, long SizeBytes, int Connections, long Commits, long? DeadRows, long? LiveRows);

/// <summary>A query of <c>pg_stat_statements</c>, the heaviest by total time.</summary>
public sealed record StatementLoad(string Database, string Query, long Calls, double TotalMs, double MeanMs);

/// <summary>What the recommendations are made of: the settings and the statistics of one cluster now.</summary>
/// <param name="Shared">The cluster takes the databases of many companies: a busy one may move away.</param>
/// <param name="DiskGb">The size of its disk in the registry.</param>
/// <param name="BlocksHit">Pages read from the cache, over every database.</param>
/// <param name="BlocksRead">Pages read from the disk.</param>
/// <param name="TempFiles">Temporary files the queries wrote since the statistics were reset.</param>
/// <param name="TempBytes">Their size.</param>
/// <param name="Statements"><see langword="null"/>: <c>pg_stat_statements</c> is not installed.</param>
public sealed record ClusterSnapshot(
    bool Shared, int? DiskGb, int Connections, int MaxConnections, long BlocksHit, long BlocksRead, long TempFiles, long TempBytes,
    IReadOnlyDictionary<string, PgSetting> Settings, IReadOnlyList<DatabaseLoad> Databases, IReadOnlyList<StatementLoad>? Statements)
{
    /// <summary>The share of the pages read from the cache; <see langword="null"/> before there is enough to judge.</summary>
    public double? CacheHit => BlocksHit + BlocksRead < 10_000 ? null : (double)BlocksHit / (BlocksHit + BlocksRead);
}

/// <summary>
/// The recommendations of the «Параметры» tab (docs/operations.md, «Рекомендации»): a pure function of the snapshot, the
/// most urgent first. A recommendation that a setting fixes carries its new value, the engineer applies it with one button;
/// a company that loads a shared cluster most is a candidate to move to a cluster of its own.
/// </summary>
public static class ClusterAdvice
{
    public const double ConnectionsWarning = 0.8;
    public const double CacheHitTarget = 0.99;
    public const double DeadRowsShare = 0.2;
    public const long TempBytesWarning = 100L * 1024 * 1024;
    private const double MaxSharedBuffers = 16d * 1024 * 1024 * 1024;
    private const double MaxWorkMem = 256d * 1024 * 1024;

    public static IReadOnlyList<Advice> Of(ClusterSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var advice = new List<Advice>();
        Connections(snapshot, advice);
        Cache(snapshot, advice);
        TempFiles(snapshot, advice);
        DeadRows(snapshot, advice);
        Disk(snapshot, advice);
        IdleTransactions(snapshot, advice);
        Statements(snapshot, advice);
        Moves(snapshot, advice);
        return [.. advice.OrderByDescending(a => a.Level)];
    }

    private static void Connections(ClusterSnapshot s, List<Advice> advice)
    {
        if (s.MaxConnections <= 0 || (double)s.Connections / s.MaxConnections < ConnectionsWarning)
        {
            return;
        }

        var share = (double)s.Connections / s.MaxConnections;
        var suggested = (int)Math.Ceiling(s.MaxConnections * 1.5 / 10) * 10;
        var busiest = s.Databases.OrderByDescending(d => d.Connections).FirstOrDefault(d => d.Connections > 0);
        advice.Add(new Advice(
            "connections", share >= 0.95 ? AdviceLevel.Critical : AdviceLevel.Warning,
            $"Заняты {s.Connections} из {s.MaxConnections} подключений ({Percent(share)})",
            "Когда свободных не останется, новые сессии получат отказ. Поднимите max_connections (каждая сессия держит память, нужен перезапуск) "
            + "или поставьте пул подключений перед сервером."
            + (busiest is null ? "" : $" Больше всего сессий у базы {busiest.Database} ({busiest.Connections})."),
            "max_connections", suggested.ToString(CultureInfo.InvariantCulture)));
    }

    private static void Cache(ClusterSnapshot s, List<Advice> advice)
    {
        if (s.CacheHit is not { } hit || hit >= CacheHitTarget || !s.Settings.TryGetValue("shared_buffers", out var buffers)
            || ClusterSettings.Bytes(buffers) is not { } bytes)
        {
            return;
        }

        var suggested = Math.Min(bytes * 2, MaxSharedBuffers);
        advice.Add(new Advice(
            "cache", AdviceLevel.Warning, $"Из кэша читается {Percent(hit)} страниц, цель от 99%",
            $"Сервер часто читает с диска: shared_buffers {buffers.Display}. Увеличьте его до четверти памяти сервера (нужен перезапуск), "
            + "если память есть; иначе это знак, что кластеру тесно.",
            suggested > bytes ? "shared_buffers" : null, suggested > bytes ? ClusterSettings.Megabytes(suggested) : null));
    }

    private static void TempFiles(ClusterSnapshot s, List<Advice> advice)
    {
        if (s.TempBytes < TempBytesWarning || !s.Settings.TryGetValue("work_mem", out var workMem) || ClusterSettings.Bytes(workMem) is not { } bytes)
        {
            return;
        }

        var suggested = Math.Min(bytes * 2, MaxWorkMem);
        advice.Add(new Advice(
            "temp-files", AdviceLevel.Warning, $"Запросы пишут временные файлы: {s.TempFiles} на {Size(s.TempBytes)}",
            $"Сортировкам и хешам не хватает work_mem ({workMem.Display}), и они уходят на диск. Его берёт каждый узел каждого запроса: "
            + "поднимайте понемногу.",
            suggested > bytes ? "work_mem" : null, suggested > bytes ? ClusterSettings.Megabytes(suggested) : null));
    }

    private static void DeadRows(ClusterSnapshot s, List<Advice> advice)
    {
        var bloated = s.Databases
            .Where(d => d.DeadRows is > 10_000 && d.LiveRows is not null && (double)d.DeadRows!.Value / (d.DeadRows.Value + d.LiveRows.Value) > DeadRowsShare)
            .OrderByDescending(d => d.DeadRows)
            .ToList();
        if (bloated.Count == 0)
        {
            return;
        }

        var factor = s.Settings.TryGetValue("autovacuum_vacuum_scale_factor", out var f)
            && double.TryParse(f.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0.2;
        advice.Add(new Advice(
            "dead-rows", AdviceLevel.Warning, $"Мёртвых строк больше 20% в {bloated.Count} {Bases(bloated.Count)}",
            $"Автоочистка не успевает: {string.Join(", ", bloated.Take(3).Select(d => $"{d.Database} ({Percent((double)d.DeadRows!.Value / (d.DeadRows.Value + d.LiveRows!.Value))})"))}. "
            + "Таблицы распухают, запросы читают лишнее. Пусть она приходит раньше.",
            factor > 0.05 ? "autovacuum_vacuum_scale_factor" : null, factor > 0.05 ? "0.05" : null));
    }

    private static void Disk(ClusterSnapshot s, List<Advice> advice)
    {
        if (s.DiskGb is not { } disk)
        {
            return;
        }

        var used = s.Databases.Sum(d => d.SizeBytes) / (disk * 1024d * 1024 * 1024);
        if (used >= 0.8)
        {
            advice.Add(new Advice(
                "disk", used >= 0.9 ? AdviceLevel.Critical : AdviceLevel.Warning, $"Базы компаний заняли {Percent(used)} диска",
                "Увеличьте диск кластера или перенесите самую большую компанию на другой кластер."));
        }
    }

    private static void IdleTransactions(ClusterSnapshot s, List<Advice> advice)
    {
        if (s.Settings.TryGetValue("idle_in_transaction_session_timeout", out var idle) && idle.Value == "0")
        {
            advice.Add(new Advice(
                "idle-in-transaction", AdviceLevel.Info, "Зависшие транзакции не закрываются",
                "Сессия, которая начала транзакцию и пропала, держит подключение и блокировки до разрыва. Десяти минут хватает любой работе LeaseCore.",
                "idle_in_transaction_session_timeout", "10min"));
        }
    }

    private static void Statements(ClusterSnapshot s, List<Advice> advice)
    {
        if (s.Statements is null)
        {
            advice.Add(new Advice(
                "statements", AdviceLevel.Info, "Нет статистики запросов",
                "Расширение pg_stat_statements не установлено: без него не видно, какие запросы нагружают сервер. Оно требует "
                + "shared_preload_libraries и перезапуска (CloudNativePG включает его сам, когда задан любой параметр pg_stat_statements.*)."));
            return;
        }

        foreach (var slow in s.Statements.Where(q => q.MeanMs >= 500).Take(3))
        {
            advice.Add(new Advice(
                "slow-query", AdviceLevel.Info, $"Медленный запрос в {slow.Database}: в среднем {Math.Round(slow.MeanMs).ToString(CultureInfo.InvariantCulture)} мс",
                $"{slow.Calls} вызовов, всего {Math.Round(slow.TotalMs / 1000).ToString(CultureInfo.InvariantCulture)} с. {Shorten(slow.Query)}"));
        }
    }

    /// <summary>On a shared cluster, the company that takes most of its disk, sessions or transactions is a candidate to move.</summary>
    private static void Moves(ClusterSnapshot s, List<Advice> advice)
    {
        var companies = s.Databases.Where(d => d.TenantId is not null).ToList();
        if (!s.Shared || companies.Count < 2)
        {
            return;
        }

        var size = Math.Max(1, companies.Sum(d => d.SizeBytes));
        var commits = Math.Max(1, companies.Sum(d => d.Commits));
        var candidates = companies
            .Select(d => (Db: d, Size: (double)d.SizeBytes / size, Busy: (double)d.Commits / commits,
                Sessions: s.MaxConnections > 0 ? (double)d.Connections / s.MaxConnections : 0))
            .Where(x => x.Size >= 0.4 || x.Busy >= 0.5 || x.Sessions >= 0.3)
            .OrderByDescending(x => Math.Max(x.Size, Math.Max(x.Busy, x.Sessions)))
            .Take(2);
        foreach (var (db, share, busy, sessions) in candidates)
        {
            var why = new List<string>();
            if (share >= 0.4)
            {
                why.Add($"{Percent(share)} объёма");
            }

            if (busy >= 0.5)
            {
                why.Add($"{Percent(busy)} транзакций");
            }

            if (sessions >= 0.3)
            {
                why.Add($"{Percent(sessions)} подключений");
            }

            advice.Add(new Advice(
                "move", AdviceLevel.Info, $"«{db.TenantName}» нагружает общий кластер",
                $"На неё приходится {string.Join(", ", why)} кластера. Перенос на выделенный кластер разгрузит соседей и даст ей свои параметры.",
                TenantId: db.TenantId));
        }
    }

    private static string Percent(double share) => $"{Math.Round(share * 100).ToString(CultureInfo.InvariantCulture)}%";

    private static string Bases(int count) => count % 10 == 1 && count % 100 != 11 ? "базе" : "базах";

    private static string Size(long bytes) => bytes >= 1L << 30
        ? $"{(bytes / (double)(1L << 30)).ToString("0.#", CultureInfo.InvariantCulture)} ГБ"
        : $"{(bytes / (double)(1L << 20)).ToString("0", CultureInfo.InvariantCulture)} МБ";

    private static string Shorten(string query)
    {
        var line = string.Join(' ', query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length <= 160 ? line : line[..157] + "...";
    }
}
