using LeaseCore.Reference.Domain;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.UnitTests.Reference;

/// <summary>Design R4: the fields of a dictionary and the values of an entry checked against them.</summary>
public sealed class DictionaryFieldTests
{
    private static readonly IReadOnlySet<string> Countries = new HashSet<string> { "BY", "CN" };

    [Fact]
    public void A_kept_field_keeps_its_key_and_a_new_one_gets_the_next()
    {
        var brands = ReferenceDictionary.Create("brands", "Марки", false);
        brands.SetFields([new(null, "Страна", DictionaryFieldType.Dictionary, "countries", true), new(null, "Сайт", DictionaryFieldType.Text, null, false)]);
        var country = brands.Fields[0].Key;

        brands.SetFields([new(country, "Страна производства", DictionaryFieldType.Dictionary, "countries", true), new(null, "Год", DictionaryFieldType.Number, null, false)]);

        Assert.Equal(["f1", "f3"], brands.Fields.Select(f => f.Key));
        Assert.Equal("Страна производства", brands.Fields[0].Name);
    }

    [Fact]
    public void Fields_with_the_same_name_or_a_dictionary_field_without_a_dictionary_are_refused()
    {
        var brands = ReferenceDictionary.Create("brands", "Марки", false);

        var same = Assert.Throws<DomainValidationException>(() => brands.SetFields([new(null, "Страна", DictionaryFieldType.Text, null, false), new(null, "страна", DictionaryFieldType.Text, null, false)]));
        var self = Assert.Throws<DomainValidationException>(() => brands.SetFields([new(null, "Родство", DictionaryFieldType.Dictionary, "brands", false)]));
        var builtIn = Assert.Throws<DomainValidationException>(() => brands.SetFields([new(null, "Название", DictionaryFieldType.Text, null, false)]));

        Assert.Contains("fields[1].name", same.Errors.Keys);
        Assert.Contains("fields[0].dictionaryCode", self.Errors.Keys);
        Assert.Contains("fields[0].name", builtIn.Errors.Keys);
    }

    [Fact]
    public void Values_are_checked_by_type_and_normalized()
    {
        IReadOnlyList<DictionaryField> fields =
        [
            new("f1", "Страна", DictionaryFieldType.Dictionary, "countries", true),
            new("f2", "Мощность", DictionaryFieldType.Number, null, false),
            new("f3", "С даты", DictionaryFieldType.Date, null, false),
        ];

        var values = DictionaryFields.Check(fields, new Dictionary<string, string?> { ["f1"] = "CN", ["f2"] = "1 330,50", ["f3"] = "", ["f9"] = "лишнее" }, _ => Countries);
        var wrong = Assert.Throws<DomainValidationException>(() =>
            DictionaryFields.Check(fields, new Dictionary<string, string?> { ["f1"] = "XX", ["f2"] = "много", ["f3"] = "31.02.2026" }, _ => Countries));
        var missing = Assert.Throws<DomainValidationException>(() => DictionaryFields.Check(fields, null, _ => Countries));

        Assert.Equal(new Dictionary<string, string> { ["f1"] = "CN", ["f2"] = "1330.50" }, values);
        Assert.Equal(["attributes.f1", "attributes.f2", "attributes.f3"], wrong.Errors.Keys.Order());
        Assert.Equal(["attributes.f1"], missing.Errors.Keys);
    }

    [Fact]
    public void An_entry_archived_the_day_it_starts_was_never_in_force_and_comes_back_open()
    {
        var dictionary = ReferenceDictionary.Create("brands", "Марки", false);
        var day = new DateOnly(2026, 11, 5);
        var entry = DictionaryEntry.Create(dictionary, "maz", "МАЗ", 1, day, null, null, []);

        entry.Close(day);
        var archived = entry.IsActiveOn(day);
        entry.Reopen([entry]);

        Assert.False(archived);
        Assert.Null(entry.ValidTo);
        Assert.Throws<DomainException>(() => entry.Close(day.AddDays(-1)));
    }
}
