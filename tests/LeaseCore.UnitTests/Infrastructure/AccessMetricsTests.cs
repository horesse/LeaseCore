using System.Diagnostics.Metrics;
using LeaseCore.Infrastructure.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace LeaseCore.UnitTests.Infrastructure;

/// <summary>ORG-23: the calls to OpenFGA the health check looks at.</summary>
public sealed class AccessMetricsTests
{
    [Fact]
    public async Task Recent_counts_the_calls_and_the_failures_and_takes_the_95th_percentile()
    {
        using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var settings = new AccessSettings(new Uri("http://localhost:8080"), null, "leasecore", null, TimeSpan.FromMilliseconds(250));
        var metrics = new AccessMetrics(services.GetRequiredService<IMeterFactory>(), settings, NullLogger<AccessMetrics>.Instance);

        Assert.Equal(new AccessCallStats(0, 0, TimeSpan.Zero), metrics.Recent());
        for (var i = 0; i < 19; i++)
        {
            Assert.Equal(i, await metrics.TimeAsync("check", () => Task.FromResult(i)));
        }

        await Assert.ThrowsAsync<HttpRequestException>(() => metrics.TimeAsync<int>("check", () => throw new HttpRequestException("down")));
        var recent = metrics.Recent();

        Assert.Equal((20, 1), (recent.Calls, recent.Failures));
        Assert.True(recent.P95 < TimeSpan.FromSeconds(1));
    }
}
