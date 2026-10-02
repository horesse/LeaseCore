using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace LeaseCore.Infrastructure.Time;

/// <summary>
/// The company's clock: system time, with the company's time zone as the local one. A business date ("today", a
/// payment day, the date a version takes effect) is <c>clock.GetLocalNow()</c> in this zone, whatever zone the host
/// runs in: a server in UTC would otherwise be a day behind Minsk from 21:00 to midnight.
/// </summary>
public sealed class BusinessTimeProvider(TimeProvider inner, TimeZoneInfo zone) : TimeProvider
{
    /// <summary>The zone when <see cref="BusinessTime.TimeZoneKey"/> is not set.</summary>
    public const string DefaultTimeZone = "Europe/Minsk";

    public override TimeZoneInfo LocalTimeZone => zone;

    public override DateTimeOffset GetUtcNow() => inner.GetUtcNow();

    public override long GetTimestamp() => inner.GetTimestamp();

    public override long TimestampFrequency => inner.TimestampFrequency;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
        inner.CreateTimer(callback, state, dueTime, period);
}

public static class BusinessTime
{
    /// <summary>IANA id of the company's time zone.</summary>
    public const string TimeZoneKey = "Business:TimeZone";

    /// <summary>The company's time zone from <see cref="TimeZoneKey"/>, Minsk by default.</summary>
    public static TimeZoneInfo Zone(Microsoft.Extensions.Configuration.IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return TimeZoneInfo.FindSystemTimeZoneById(configuration[TimeZoneKey] is { Length: > 0 } id ? id : BusinessTimeProvider.DefaultTimeZone);
    }

    /// <summary>Registers <see cref="BusinessTimeProvider"/> as the <see cref="TimeProvider"/> of the application.</summary>
    public static TBuilder AddBusinessTime<TBuilder>(this TBuilder builder)
        where TBuilder : IHostApplicationBuilder
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.RemoveAll<TimeProvider>();
        builder.Services.AddSingleton<TimeProvider>(new BusinessTimeProvider(TimeProvider.System, Zone(builder.Configuration)));
        return builder;
    }
}
