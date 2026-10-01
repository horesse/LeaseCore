using LeaseCore.Informing.Domain;
using LeaseCore.Informing.Letters;
using LeaseCore.Informing.Seeding;

namespace LeaseCore.UnitTests.Informing;

/// <summary>INF-1: the base letters of a new stand pass the same checks an administrator's letters do.</summary>
public sealed class BaseLettersTests
{
    public static TheoryData<string> Names => [.. BaseLetters.All.Select(l => l.Name)];

    [Theory]
    [MemberData(nameof(Names))]
    public void Base_letter_uses_only_the_tags_and_fields_of_its_event(string name)
    {
        var letter = BaseLetters.All.Single(l => l.Name == name);
        var definition = EventCatalog.For(letter.Event);
        var known = definition.Fields.Select(f => f.Name).ToHashSet(StringComparer.Ordinal);

        Assert.Empty(TemplateText.Unknown(letter.Subject, letter.Body, known));
        Assert.Empty(ConditionFormula.Check(letter.Conditions, null, definition));
        Assert.True(letter.Name.Length <= Template.NameMaxLength && letter.Subject.Length <= Template.SubjectMaxLength);
        Assert.True(definition.Timing == EventTiming.Dated || letter.OffsetDays == 0);
        Assert.DoesNotContain(letter.Attachments, a => a.Kind == AttachmentKind.File);
    }

    [Fact]
    public void Every_event_has_a_base_letter_and_names_are_unique()
    {
        Assert.Equal(EventCatalog.Events.Select(e => e.Event).Order(), BaseLetters.All.Select(l => l.Event).Distinct().Order());
        Assert.Equal(BaseLetters.All.Count, BaseLetters.All.Select(l => l.Name).Distinct(StringComparer.Ordinal).Count());
    }
}
