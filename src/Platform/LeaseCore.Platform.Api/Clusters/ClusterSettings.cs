using System.Globalization;
using System.Text.RegularExpressions;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Platform.Api.Clusters;

/// <summary>A PostgreSQL setting as the server reports it (<c>pg_settings</c>).</summary>
/// <param name="Name">The setting.</param>
/// <param name="Value">Its value now, in <paramref name="Unit"/>.</param>
/// <param name="Unit">Its unit: <c>8kB</c>, <c>kB</c>, <c>MB</c>, <c>ms</c>, <c>s</c>, <c>min</c>; <see langword="null"/> without one.</param>
/// <param name="Type"><c>integer</c>, <c>real</c>, <c>bool</c>, <c>enum</c> or <c>string</c>.</param>
/// <param name="Min">The least value, in the unit.</param>
/// <param name="Max">The greatest value, in the unit.</param>
/// <param name="Choices">The values of an <c>enum</c>.</param>
/// <param name="Context"><c>postmaster</c>: a new value takes a restart of the server.</param>
/// <param name="Default">The value the server starts with when no one set it.</param>
/// <param name="PendingRestart">A value set waits for a restart.</param>
public sealed record PgSetting(
    string Name, string Value, string? Unit, string Type, double? Min, double? Max, IReadOnlyList<string> Choices, string Context, string Default,
    bool PendingRestart)
{
    /// <summary>A new value is taken on a restart of the server, not on a reload.</summary>
    public bool NeedsRestart => Context == "postmaster";

    /// <summary>The value for a person: <c>128 MB</c>, <c>30 s</c>, <c>0.2</c>.</summary>
    public string Display => ClusterSettings.Display(Value, Unit, Type);
}

/// <summary>
/// The PostgreSQL settings the platform lets an engineer change (docs/operations.md, «Параметры PostgreSQL»), and the check
/// of a value before it goes to the server: a pure function, the server is asked only for its own limits (<see cref="PgSetting"/>).
/// The rest of the settings are the operator's or the image's: replication, the archive, the paths, the libraries.
/// </summary>
public static partial class ClusterSettings
{
    /// <summary>The settings of the tab, by group, with what each one is for.</summary>
    public static readonly IReadOnlyDictionary<string, (string Group, string Purpose)> Allowed = new Dictionary<string, (string, string)>(StringComparer.Ordinal)
    {
        ["max_connections"] = ("Подключения", "Сколько сессий принимает сервер; каждая держит память, при нехватке лучше пул (PgBouncer)."),
        ["idle_in_transaction_session_timeout"] = ("Подключения", "Закрывает сессию, которая забыла закончить транзакцию и держит блокировки."),
        ["statement_timeout"] = ("Подключения", "Прерывает запрос дольше этого времени; 0 без ограничения."),
        ["shared_buffers"] = ("Память", "Кэш страниц самого PostgreSQL; обычно четверть памяти сервера."),
        ["effective_cache_size"] = ("Память", "Сколько памяти под кэш есть у сервера вместе с ОС: подсказка планировщику."),
        ["work_mem"] = ("Память", "Память на сортировку и хеш в одном узле запроса; не хватает, и запрос пишет временные файлы."),
        ["maintenance_work_mem"] = ("Память", "Память для VACUUM, создания индексов и миграций."),
        ["temp_file_limit"] = ("Память", "Предел временных файлов одной сессии; -1 без предела."),
        ["random_page_cost"] = ("Планировщик", "Цена случайного чтения страницы; для SSD около 1.1."),
        ["effective_io_concurrency"] = ("Планировщик", "Сколько одновременных чтений выдерживает диск; для SSD около 200."),
        ["max_parallel_workers_per_gather"] = ("Планировщик", "Сколько процессов помогает одному запросу."),
        ["max_wal_size"] = ("Журнал", "Объём WAL между контрольными точками; мало, и они идут слишком часто."),
        ["min_wal_size"] = ("Журнал", "Сколько WAL сервер держит для повторного использования."),
        ["checkpoint_completion_target"] = ("Журнал", "Доля интервала, за которую контрольная точка пишет страницы."),
        ["autovacuum_max_workers"] = ("Очистка", "Сколько процессов автоочистки работает одновременно."),
        ["autovacuum_naptime"] = ("Очистка", "Как часто автоочистка проверяет каждую базу."),
        ["autovacuum_vacuum_scale_factor"] = ("Очистка", "Доля мёртвых строк таблицы, после которой её чистит автоочистка."),
        ["autovacuum_analyze_scale_factor"] = ("Очистка", "Доля изменённых строк, после которой обновляется статистика."),
        ["log_min_duration_statement"] = ("Журналирование", "Пишет в лог запросы дольше этого времени; -1 не пишет."),
    };

    private static readonly Dictionary<string, double> Memory = new(StringComparer.Ordinal)
    {
        ["B"] = 1,
        ["kB"] = 1024,
        ["MB"] = 1024d * 1024,
        ["GB"] = 1024d * 1024 * 1024,
        ["TB"] = 1024d * 1024 * 1024 * 1024,
    };

    private static readonly Dictionary<string, double> Time = new(StringComparer.Ordinal)
    {
        ["us"] = 0.001,
        ["ms"] = 1,
        ["s"] = 1000,
        ["min"] = 60_000,
        ["h"] = 3_600_000,
        ["d"] = 86_400_000,
    };

    /// <summary>
    /// The value as the server takes it, or a <see cref="DomainException"/> that says why not: a setting outside
    /// <see cref="Allowed"/>, a number outside its limits, a unit of another kind, a word not among its choices.
    /// </summary>
    public static string Normalize(PgSetting setting, string value)
    {
        ArgumentNullException.ThrowIfNull(setting);
        if (!Allowed.ContainsKey(setting.Name))
        {
            throw new DomainException($"Параметр {setting.Name} задаёт оператор или образ, из платформы его не меняют.");
        }

        var text = value?.Trim() ?? "";
        if (text.Length is 0 or > 100)
        {
            throw new DomainException($"Укажите значение {setting.Name}.");
        }

        switch (setting.Type)
        {
            case "bool":
                return text.ToLowerInvariant() switch
                {
                    "on" or "true" or "yes" or "1" => "on",
                    "off" or "false" or "no" or "0" => "off",
                    _ => throw new DomainException($"{setting.Name}: on или off."),
                };
            case "enum":
                return setting.Choices.FirstOrDefault(c => string.Equals(c, text, StringComparison.OrdinalIgnoreCase))
                    ?? throw new DomainException($"{setting.Name}: одно из {string.Join(", ", setting.Choices)}.");
            case "integer" or "real":
                var amount = InUnit(setting, text);
                if (setting.Type == "integer" && setting.Unit is null && amount != Math.Floor(amount))
                {
                    throw new DomainException($"{setting.Name}: целое число.");
                }

                if (amount < setting.Min || amount > setting.Max)
                {
                    throw new DomainException(
                        $"{setting.Name}: от {Display(Number(setting.Min!.Value), setting.Unit, setting.Type)} до {Display(Number(setting.Max!.Value), setting.Unit, setting.Type)}.");
                }

                return text.Replace(" ", "", StringComparison.Ordinal);
            default:
                return text;
        }
    }

    /// <summary>The value in the unit of the setting: <c>256MB</c> of <c>work_mem</c> is 262144 (kB).</summary>
    public static double InUnit(PgSetting setting, string text)
    {
        ArgumentNullException.ThrowIfNull(setting);
        var match = Amount().Match(text.Replace(" ", "", StringComparison.Ordinal));
        if (!match.Success || !double.TryParse(match.Groups["n"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            throw new DomainException($"{setting.Name}: число{(setting.Unit is null ? "" : ", можно с единицей (MB, GB, s, min)")}.");
        }

        var unit = match.Groups["u"].Value;
        if (unit.Length == 0)
        {
            return number;
        }

        var (scale, own) = Scale(setting.Unit);
        var table = own is null ? null : Memory.ContainsKey(own) ? Memory : Time;
        if (table is null || !table.TryGetValue(unit, out var factor))
        {
            throw new DomainException($"{setting.Name}: единица {unit} не подходит{(setting.Unit is null ? ", у параметра нет единиц" : "")}.");
        }

        return number * factor / (scale * table[own!]);
    }

    /// <summary>The value for a person, in the largest unit it divides into: <c>16384</c> of <c>8kB</c> is <c>128 MB</c>.</summary>
    public static string Display(string value, string? unit, string type)
    {
        if (type is not ("integer" or "real") || unit is null || !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
        {
            return value;
        }

        var (scale, own) = Scale(unit);
        if (own is null || number < 0)
        {
            return $"{value} {unit}";
        }

        var table = Memory.ContainsKey(own) ? Memory : Time;
        var amount = number * scale * table[own];
        var best = table.Where(u => u.Value >= table[own] && amount % u.Value == 0).OrderByDescending(u => u.Value).FirstOrDefault();
        return best.Key is null
            ? $"{value} {unit}"
            : $"{(amount / best.Value).ToString(CultureInfo.InvariantCulture)} {best.Key}";
    }

    /// <summary>The value in bytes of a memory setting; <see langword="null"/> for another.</summary>
    public static double? Bytes(PgSetting setting)
    {
        ArgumentNullException.ThrowIfNull(setting);
        var (scale, own) = Scale(setting.Unit);
        return own is not null && Memory.TryGetValue(own, out var factor) && double.TryParse(setting.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)
            ? n * scale * factor
            : null;
    }

    /// <summary>A memory amount as the server takes it: whole megabytes.</summary>
    public static string Megabytes(double bytes) => $"{Math.Max(1, (long)Math.Ceiling(bytes / Memory["MB"])).ToString(CultureInfo.InvariantCulture)}MB";

    private static string Number(double value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>A unit of <c>pg_settings</c> with its multiplier: <c>8kB</c> is 8 of <c>kB</c>.</summary>
    private static (double Scale, string? Unit) Scale(string? unit)
    {
        if (unit is null)
        {
            return (1, null);
        }

        var match = Amount().Match(unit);
        var own = match.Success && match.Groups["n"].Value.Length > 0 ? match.Groups["u"].Value : unit;
        var scale = match.Success && match.Groups["n"].Value.Length > 0 ? double.Parse(match.Groups["n"].Value, CultureInfo.InvariantCulture) : 1;
        return Memory.ContainsKey(own) || Time.ContainsKey(own) ? (scale, own) : (1, null);
    }

    [GeneratedRegex(@"^(?<n>-?\d*\.?\d*)(?<u>[a-zA-Z]*)$")]
    private static partial Regex Amount();
}
