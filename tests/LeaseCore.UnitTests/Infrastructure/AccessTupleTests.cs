using CsCheck;
using LeaseCore.Infrastructure.Authorization;
using LeaseCore.Infrastructure.Scoping;

namespace LeaseCore.UnitTests.Infrastructure;

/// <summary>
/// ORG-17: the tuples OpenFGA holds become the ones the data says after one diff, and the units a viewer sees reduce to
/// the roots of their subtrees without losing or adding a unit (pure, CsCheck).
/// </summary>
public sealed class AccessTupleTests
{
    private static readonly DateTimeOffset Noon = new(2026, 10, 2, 12, 0, 0, TimeSpan.Zero);

    private static readonly Gen<AccessTuple> Tuple =
        Gen.Select(Gen.Int[1, 4], Gen.OneOfConst("member", "delegate", "employee"), Gen.Int[1, 4], Gen.Int[0, 3])
            .Select((u, r, o, e) => new AccessTuple($"user:u{u}", r, $"org_unit:{o}", e == 0 ? null : Noon.AddDays(e)));

    private static readonly Gen<string> Path =
        Gen.Int[1, 3].Array[1, 4].Select(parts => "hq." + string.Join('.', parts.Select(p => $"u{p}")));

    [Fact]
    public void Applying_the_changes_gives_the_desired_tuples()
    {
        Gen.Select(Tuple.List[0, 12], Tuple.List[0, 12]).Sample((current, desired) =>
        {
            var changes = AccessChanges.Between(current, desired);

            var result = current.DistinctBy(t => t.Key).ToDictionary(t => t.Key);
            foreach (var delete in changes.Deletes)
            {
                Assert.True(result.Remove(delete.Key));
            }

            foreach (var write in changes.Writes)
            {
                Assert.True(result.TryAdd(write.Key, write));
            }

            var wanted = desired.DistinctBy(t => t.Key).ToDictionary(t => t.Key);
            Assert.Equal(wanted.Keys.ToHashSet(), result.Keys.ToHashSet());
            Assert.All(wanted.Values, t => Assert.Equal(t.ExpiresAt, result[t.Key].ExpiresAt));
            Assert.True(AccessChanges.Between(result.Values, desired).IsEmpty);
        });
    }

    [Fact]
    public void An_expiry_within_the_same_second_is_no_change()
    {
        var held = new AccessTuple("user:u1", "delegate", "org_unit:3", Noon);

        Assert.True(AccessChanges.Between([held], [held with { ExpiresAt = Noon.AddMilliseconds(400) }]).IsEmpty);
        Assert.Single(AccessChanges.Between([held], [held with { ExpiresAt = Noon.AddDays(1) }]).Writes);
    }

    [Fact]
    public void Roots_cover_exactly_the_same_units()
    {
        Path.List[0, 8].Sample(paths =>
        {
            var roots = UnitPaths.Roots(paths);

            Assert.All(paths, p => Assert.Contains(roots, r => UnitPaths.IsWithin(p, r)));
            Assert.All(roots, r => Assert.Contains(r, paths));
            Assert.All(roots, r => Assert.DoesNotContain(roots, other => other != r && UnitPaths.IsWithin(r, other)));
        });
    }

    [Theory]
    [InlineData("hq.minsk.minsk1", "hq.minsk", true)]
    [InlineData("hq.minsk", "hq.minsk", true)]
    [InlineData("hq.minsk1", "hq.minsk", false)]
    [InlineData("hq", "hq.minsk", false)]
    public void Within_means_the_unit_or_below_it(string path, string root, bool within) =>
        Assert.Equal(within, UnitPaths.IsWithin(path, root));
}
