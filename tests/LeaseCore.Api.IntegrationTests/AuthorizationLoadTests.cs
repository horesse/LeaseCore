using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using LeaseCore.Infrastructure.Authorization;
using LeaseCore.SharedKernel.Security;
using Microsoft.Extensions.DependencyInjection;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// ORG-23: OpenFGA under the load of many callers at once, past the API's cache: the questions every request asks (a
/// batch check of the company relations and the visible units) run in parallel against the store. The bound is generous,
/// it catches a model that turned slow (a deep recursion, a missing index), not a busy CI runner; the numbers go to the
/// test output. The test runs alone, after the parallel ones: next to them it measured the runner's other work.
/// </summary>
[Collection(nameof(AuthorizationLoadCollection))]
public sealed class AuthorizationLoadTests(ApiFixture api)
{
    private const int Calls = 400;
    private const int MaxConcurrentCalls = 16;

    [Fact]
    public async Task OpenFga_answers_concurrent_checks_of_the_callers_within_the_bound()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = api.Factory.Services.GetRequiredService<AccessStore>();
        var subjects = new List<string>();
        foreach (var login in new[] { "minsk1.manager", "gomel1.manager", "minsk.region.head", "accountant", "hq.admin" })
        {
            using var client = await api.CreateClientAsync(login);
            subjects.Add((await client.GetJson<Me>("/api/me")).Subject!);
        }

        var now = api.Clock.GetUtcNow();
        await store.CallerRelationsAsync(subjects[0], [], now, ct);
        // Keep concurrent callers proportional to the CPUs shared by the test process and the local OpenFGA container.
        var processors = Environment.ProcessorCount;
        var concurrency = Math.Min(MaxConcurrentCalls, 2 * processors);
        var times = new ConcurrentBag<double>();
        var total = Stopwatch.StartNew();
        await Parallel.ForAsync(0, Calls, new ParallelOptions { MaxDegreeOfParallelism = concurrency, CancellationToken = ct }, async (i, token) =>
        {
            var subject = subjects[i % subjects.Count];
            var started = Stopwatch.GetTimestamp();
            if (i % 2 == 0)
            {
                await store.CallerRelationsAsync(subject, [], now, token);
            }
            else
            {
                await store.UnitsAsync(subject, AccessModel.RelationOf(Permissions.ContractRead), now, token);
            }

            times.Add(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        });
        total.Stop();

        var sorted = times.Order().ToList();
        var p50 = sorted[sorted.Count / 2];
        var p95 = sorted[(int)Math.Ceiling(sorted.Count * 0.95) - 1];
        TestContext.Current.TestOutputHelper?.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"OpenFGA: {Calls} calls, {concurrency} at once on {processors} CPUs, {Calls / total.Elapsed.TotalSeconds:0} per second; p50 {p50:0} ms, p95 {p95:0} ms, max {sorted[^1]:0} ms"));
        Assert.Equal(Calls, sorted.Count);
        Assert.True(p95 < 1_000, $"p95 {p95:0} ms");
    }

    private sealed record Me(string? Subject, string? UserName, long? PartyId, string[] Permissions);
}

/// <summary>The OpenFGA load test: alone, so the bound measures OpenFGA, not the tests that run beside it.</summary>
[CollectionDefinition(nameof(AuthorizationLoadCollection), DisableParallelization = true)]
public sealed class AuthorizationLoadCollection;
