namespace LeaseCore.Api.IntegrationTests;

/// <summary>Real time moved forward by whole days: what the API takes for today when a scenario needs time to pass.</summary>
public sealed class TestClock : TimeProvider
{
    private long _offsetTicks;

    public override DateTimeOffset GetUtcNow() => System.GetUtcNow() + TimeSpan.FromTicks(Volatile.Read(ref _offsetTicks));

    /// <summary>The company's zone, as in the API (<c>BusinessTimeProvider</c>), not the test machine's.</summary>
    public override TimeZoneInfo LocalTimeZone { get; } = TimeZoneInfo.FindSystemTimeZoneById(LeaseCore.Infrastructure.Time.BusinessTimeProvider.DefaultTimeZone);

    /// <summary>Today as the API sees it.</summary>
    public DateOnly Today => DateOnly.FromDateTime(GetLocalNow().Date);

    /// <summary>Moves today to <paramref name="date"/>; time only goes forward, as history and the ledger expect.</summary>
    public void MoveTo(DateOnly date)
    {
        var days = date.DayNumber - Today.DayNumber;
        if (days < 0)
        {
            throw new InvalidOperationException($"The clock goes forward only: {date} is before {Today}.");
        }

        Interlocked.Add(ref _offsetTicks, TimeSpan.FromDays(days).Ticks);
    }
}

/// <summary>Scenarios that move <see cref="ApiFixture.Clock"/>: they run alone, after the parallel tests.</summary>
[CollectionDefinition(nameof(ClockCollection), DisableParallelization = true)]
public sealed class ClockCollection;
