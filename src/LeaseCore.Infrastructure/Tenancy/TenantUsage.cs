using System.Globalization;
using LeaseCore.Platform.Contracts;
using LeaseCore.SharedKernel.Errors;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Wolverine;

namespace LeaseCore.Infrastructure.Tenancy;

/// <summary>The month the monthly counters (<see cref="QuotaResources.Monthly"/>) are of: from its first day in the company's time zone.</summary>
/// <param name="Month">The first day of the month.</param>
/// <param name="Start">Its first moment in the company's time zone, in UTC (as PostgreSQL's <c>timestamptz</c> takes it).</param>
public sealed record UsageMonth(DateOnly Month, DateTimeOffset Start)
{
    /// <summary>The month of <paramref name="clock"/>'s «now», in its local time zone (the company's, <c>BusinessTimeProvider</c>).</summary>
    public static UsageMonth Of(TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        var now = clock.GetLocalNow();
        var first = new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Unspecified);
        return new UsageMonth(DateOnly.FromDateTime(first), new DateTimeOffset(first, clock.LocalTimeZone.GetUtcOffset(first)).ToUniversalTime());
    }

    /// <summary><c>yyyy-MM</c>.</summary>
    public string Key => Month.ToString("yyyy-MM", CultureInfo.InvariantCulture);
}

/// <summary>
/// Measures one quota resource (<see cref="QuotaResources"/>) of the current company: a module registers its meter in
/// <c>AddXModule</c> (<see cref="TenantUsageRegistration.AddUsageMeter{T}"/>). The meter reads the company's data as the
/// system, past the visibility of the units: it counts everything the company has.
/// </summary>
public interface IUsageMeter
{
    /// <summary>One of <see cref="QuotaResources"/>.</summary>
    string Resource { get; }

    Task<long> MeasureAsync(UsageMonth month, CancellationToken ct);
}

/// <summary>
/// What the current company uses of its plan (docs/platform.md, «Квоты»): every module's meter, the report to the
/// platform (<see cref="TenantUsageReported"/>) and the check before a company takes more (<see cref="EnsureRoomAsync"/>).
/// </summary>
public sealed class TenantUsage(IEnumerable<IUsageMeter> meters, CurrentTenant current, TimeProvider clock)
{
    /// <summary>Every resource a meter measures, in the order of <see cref="QuotaResources.All"/>.</summary>
    public async Task<IReadOnlyDictionary<string, long>> MeasureAsync(CancellationToken ct)
    {
        var month = UsageMonth.Of(clock);
        var values = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var meter in meters.OrderBy(m => Order(m.Resource)))
        {
            values[meter.Resource] = await meter.MeasureAsync(month, ct);
        }

        return values;
    }

    /// <summary>The report of the company's usage now, for the platform.</summary>
    public async Task<TenantUsageReported> ReportAsync(CancellationToken ct) =>
        new(current.Required.Id, clock.GetUtcNow(), UsageMonth.Of(clock).Key, await MeasureAsync(ct));

    /// <summary>
    /// The company may take <paramref name="adding"/> more of <paramref name="resource"/>: its plan has no limit of it, the
    /// limit is an overage one, or the use stays within the limit (a soft limit allows 10% more). Otherwise
    /// <see cref="QuotaExceededException"/> (422 <c>QUOTA_EXCEEDED</c>).
    /// </summary>
    public async Task EnsureRoomAsync(string resource, long adding, CancellationToken ct)
    {
        if (await OverAsync(resource, adding, ct) is { } used)
        {
            throw new QuotaExceededException(resource, current.State!.Quota(resource)!.Limit, used, current.State.Plan);
        }
    }

    /// <summary>Like <see cref="EnsureRoomAsync"/>, for code that does not answer a request: a letter is skipped instead.</summary>
    public async Task<bool> HasRoomAsync(string resource, long adding, CancellationToken ct) => await OverAsync(resource, adding, ct) is null;

    /// <summary>The use now when <paramref name="adding"/> more would pass the plan's limit, otherwise <see langword="null"/>.</summary>
    private async Task<long?> OverAsync(string resource, long adding, CancellationToken ct)
    {
        if (current.State?.Quota(resource) is not { } quota || QuotaKinds.Ceiling(quota.Kind, quota.Limit) is not { } ceiling)
        {
            return null;
        }

        var meter = meters.FirstOrDefault(m => m.Resource == resource)
            ?? throw new InvalidOperationException($"No meter measures the quota {resource}: register one with AddUsageMeter.");
        var used = await meter.MeasureAsync(UsageMonth.Of(clock), ct);
        return used + adding > ceiling ? used : null;
    }

    private static int Order(string resource)
    {
        for (var i = 0; i < QuotaResources.All.Count; i++)
        {
            if (QuotaResources.All[i] == resource)
            {
                return i;
            }
        }

        return int.MaxValue;
    }
}

/// <summary>The company reached a limit of its plan: 422 with the code <c>QUOTA_EXCEEDED</c> and the resource.</summary>
public sealed class QuotaExceededException(string resource, long limit, long used, string? plan)
    : DomainException(
        $"Достигнут лимит тарифа{(plan is null ? string.Empty : $" «{plan}»")}: {QuotaWords.Name(resource)} — {QuotaWords.Value(resource, used)} из {QuotaWords.Value(resource, limit)}. " +
        "Чтобы добавить ещё, администратор компании может сменить тариф.")
{
    public const string Code = "QUOTA_EXCEEDED";

    public string Resource { get; } = resource;
}

/// <summary>The quotas in words for LeaseCore's messages and screens.</summary>
public static class QuotaWords
{
    private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");

    public static string Name(string resource) => resource switch
    {
        QuotaResources.Users => "пользователи",
        QuotaResources.PortalAccounts => "учётные записи портала",
        QuotaResources.Storage => "хранилище файлов",
        QuotaResources.Database => "размер базы",
        QuotaResources.ActiveContracts => "действующие договоры",
        QuotaResources.Emails => "письма в месяц",
        QuotaResources.Prints => "печать в месяц",
        QuotaResources.ApiCalls => "API-запросы в сутки",
        _ => resource,
    };

    public static string Value(string resource, long value) => resource is QuotaResources.Storage or QuotaResources.Database
        ? string.Create(Russian, $"{(decimal)value / (1L << 30):0.##} ГБ")
        : value.ToString("N0", Russian);
}

public static class TenantUsageRegistration
{
    /// <summary>A module measures a quota resource of its own (<see cref="IUsageMeter"/>).</summary>
    public static IServiceCollection AddUsageMeter<T>(this IServiceCollection services)
        where T : class, IUsageMeter
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<IUsageMeter, T>();
        // A factory, not the type: Wolverine's generated handlers then take TenantUsage from the scope as it is, with
        // every meter. Built inline, the collection came with the last registered meter only.
        services.TryAddScoped(sp => new TenantUsage(sp.GetServices<IUsageMeter>(), sp.GetRequiredService<CurrentTenant>(), sp.GetRequiredService<TimeProvider>()));
        return services;
    }

    /// <summary>The report of the current company's usage as a message to cascade from a handler.</summary>
    public static async Task<OutgoingMessages> ReportAsync(this TenantUsage usage, OutgoingMessages messages, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(usage);
        ArgumentNullException.ThrowIfNull(messages);
        messages.Add(await usage.ReportAsync(ct));
        return messages;
    }
}

/// <summary>The size of the company's database: its data and the history of Hindsight.</summary>
internal sealed class DatabaseSizeMeter(CurrentTenant current) : IUsageMeter
{
    public string Resource => QuotaResources.Database;

    public async Task<long> MeasureAsync(UsageMonth month, CancellationToken ct)
    {
        await using var connection = new Npgsql.NpgsqlConnection(current.Required.ConnectionString);
        await connection.OpenAsync(ct);
        await using var command = new Npgsql.NpgsqlCommand("select pg_database_size(current_database())", connection);
        return (long)(await command.ExecuteScalarAsync(ct))!;
    }
}
