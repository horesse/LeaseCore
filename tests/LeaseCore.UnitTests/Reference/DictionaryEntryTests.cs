using LeaseCore.Reference.Domain;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.UnitTests.Reference;

/// <summary>REF-1: entries have business periods [from, to) that never overlap for one code.</summary>
public sealed class DictionaryEntryTests
{
    private static readonly ReferenceDictionary Flat = ReferenceDictionary.Create("seasons", "Сезоны", isHierarchical: false);

    [Fact]
    public void Same_code_with_overlapping_period_is_a_conflict()
    {
        var first = DictionaryEntry.Create(Flat, "winter", "Зима", 1, new DateOnly(2025, 1, 1), new DateOnly(2026, 1, 1), null, []);

        Assert.Throws<ConflictException>(() =>
            DictionaryEntry.Create(Flat, "winter", "Зима-2", 1, new DateOnly(2025, 6, 1), null, null, [first]));
    }

    [Fact]
    public void Same_code_may_continue_right_after_the_previous_period()
    {
        var first = DictionaryEntry.Create(Flat, "winter", "Зима", 1, new DateOnly(2025, 1, 1), new DateOnly(2026, 1, 1), null, []);

        var next = DictionaryEntry.Create(Flat, "winter", "Зимний сезон", 1, new DateOnly(2026, 1, 1), null, null, [first]);

        Assert.False(first.IsActiveOn(new DateOnly(2026, 1, 1)));
        Assert.True(next.IsActiveOn(new DateOnly(2026, 1, 1)));
    }

    [Fact]
    public void Period_end_must_follow_start()
    {
        Assert.Throws<DomainException>(() =>
            DictionaryEntry.Create(Flat, "winter", "Зима", 1, new DateOnly(2025, 1, 1), new DateOnly(2025, 1, 1), null, []));
    }

    [Fact]
    public void Parent_is_allowed_only_in_hierarchical_dictionary()
    {
        var parent = DictionaryEntry.Create(Flat, "all", "Все", 0, new DateOnly(2025, 1, 1), null, null, []);

        Assert.Throws<DomainException>(() =>
            DictionaryEntry.Create(Flat, "winter", "Зима", 1, new DateOnly(2025, 1, 1), null, parent, []));
    }
}
