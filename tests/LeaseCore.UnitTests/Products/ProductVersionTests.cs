using LeaseCore.Products.Domain;
using LeaseCore.SharedKernel.Errors;
using static LeaseCore.UnitTests.Products.ProductFixtures;

namespace LeaseCore.UnitTests.Products;

/// <summary>PRD-4: draft → published → archive, immutable content, non-overlapping periods.</summary>
public sealed class ProductVersionTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 26, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Publishing_a_new_version_closes_the_previous_period()
    {
        var product = Product();
        var v1 = Draft(product);
        v1.Save(AgroTerms(12), new ApplicationForm(), [OldMachineryAdvance]);
        v1.Publish(new DateOnly(2026, 1, 1), null, [], Now);

        var v2 = Draft(product, 2, v1);
        v2.Save(AgroTerms(14), v2.Form, v2.Rules);
        v2.Publish(new DateOnly(2026, 6, 1), null, [v1], Now);

        Assert.Equal(new DateOnly(2026, 6, 1), v1.ValidTo);
        Assert.True(v1.IsActiveOn(new DateOnly(2026, 5, 31)));
        Assert.False(v1.IsActiveOn(new DateOnly(2026, 6, 1)));
        Assert.True(v2.IsActiveOn(new DateOnly(2026, 6, 1)));
        Assert.Equal(12, v1.Terms.Rate.Value);
        Assert.Equal([OldMachineryAdvance], v2.Rules);
    }

    [Fact]
    public void Published_version_does_not_change()
    {
        var v1 = Draft(Product());
        v1.Publish(new DateOnly(2026, 1, 1), null, [], Now);

        Assert.Throws<ConflictException>(() => v1.Save(AgroTerms(), new ApplicationForm(), []));
        Assert.Throws<ConflictException>(() => v1.Publish(new DateOnly(2026, 2, 1), null, [], Now));
    }

    [Fact]
    public void Only_a_draft_can_be_deleted()
    {
        var v1 = Draft(Product());
        v1.EnsureDeletable();
        v1.Publish(new DateOnly(2026, 1, 1), null, [], Now);

        var error = Assert.Throws<ConflictException>(v1.EnsureDeletable);

        Assert.Contains("нельзя удалить", error.Message);
    }

    [Theory]
    [InlineData(2026, 1, 1)]
    [InlineData(2025, 12, 31)]
    public void New_version_cannot_start_before_or_with_a_published_one(int year, int month, int day)
    {
        var product = Product();
        var v1 = Draft(product);
        v1.Publish(new DateOnly(2026, 1, 1), null, [], Now);
        var v2 = Draft(product, 2, v1);

        var error = Assert.Throws<ConflictException>(() => v2.Publish(new DateOnly(year, month, day), null, [v1], Now));

        Assert.Contains("пересекается с версией 1", error.Message);
        Assert.Null(v1.ValidTo);
    }

    [Fact]
    public void Gap_after_a_closed_period_is_kept_and_end_must_follow_start()
    {
        var product = Product();
        var v1 = Draft(product);
        v1.Publish(new DateOnly(2026, 1, 1), new DateOnly(2026, 3, 1), [], Now);
        var v2 = Draft(product, 2, v1);

        Assert.Throws<DomainException>(() => v2.Publish(new DateOnly(2026, 5, 1), new DateOnly(2026, 5, 1), [v1], Now));
        v2.Publish(new DateOnly(2026, 5, 1), null, [v1], Now);

        Assert.Equal(new DateOnly(2026, 3, 1), v1.ValidTo);
        Assert.False(v1.IsActiveOn(new DateOnly(2026, 4, 1)) || v2.IsActiveOn(new DateOnly(2026, 4, 1)));
    }

    [Fact]
    public void Archived_version_is_not_offered_and_does_not_block_periods()
    {
        var product = Product();
        var v1 = Draft(product);
        v1.Publish(new DateOnly(2026, 1, 1), null, [], Now);
        v1.Archive();
        var v2 = Draft(product, 2, v1);

        v2.Publish(new DateOnly(2026, 1, 1), null, [v1], Now);

        Assert.False(v1.IsActiveOn(new DateOnly(2026, 2, 1)));
        Assert.True(v2.IsActiveOn(new DateOnly(2026, 2, 1)));
        Assert.Throws<DomainException>(() => Draft(product, 3).Archive());
    }
}
