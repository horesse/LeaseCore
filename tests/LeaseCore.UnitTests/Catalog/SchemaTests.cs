using LeaseCore.Catalog.Domain;
using LeaseCore.SharedKernel.Errors;
using static LeaseCore.UnitTests.Catalog.CatalogFixtures;

namespace LeaseCore.UnitTests.Catalog;

/// <summary>CHR-1 rules per type, CHR-2 inheritance, CHR-3 publish, CHR-5 frozen type.</summary>
public sealed class SchemaTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 26, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Child_version_inherits_parent_items_and_is_frozen_after_publish()
    {
        var vin = Definition("vin", CharacteristicType.String);
        var year = Definition("year", CharacteristicType.Integer);
        var seats = Definition("seats", CharacteristicType.Integer);
        var all = new[] { vin, year, seats }.ToDictionary(d => d.Id);
        var transport = Type("transport");
        var car = Type("car", transport);

        var parent = AssetSchemaVersion.Draft(transport, 1, [], all);
        parent.SetItems([new SchemaItem(vin.Id, "", 0, true, "Идентификация"), new SchemaItem(year.Id, "", 0, true, null)], all);
        parent.Publish([], all, Now);
        var child = AssetSchemaVersion.Draft(car, 1, [], all);
        child.SetItems([new SchemaItem(seats.Id, "", 0, false, null)], all);
        child.Publish(parent.Items, all, Now);

        Assert.Equal(["vin", "year", "seats"], child.Items.OrderBy(i => i.Order).Select(i => i.Code));
        Assert.Equal([true, true, false], child.Items.OrderBy(i => i.Order).Select(i => i.Inherited));
        Assert.All(all.Values, d => Assert.True(d.IsInUse));
        Assert.Throws<ConflictException>(() => child.SetItems([], all));
    }

    [Fact]
    public void Child_cannot_repeat_a_parent_characteristic()
    {
        var vin = Definition("vin", CharacteristicType.String);
        var all = new[] { vin }.ToDictionary(d => d.Id);
        var transport = Type("transport");
        var parent = AssetSchemaVersion.Draft(transport, 1, [], all);
        parent.SetItems([new SchemaItem(vin.Id, "", 0, true, null)], all);
        parent.Publish([], all, Now);
        var child = AssetSchemaVersion.Draft(Type("car", transport), 1, [], all);
        child.SetItems([new SchemaItem(vin.Id, "", 0, true, null)], all);

        Assert.Throws<DomainException>(() => child.Publish(parent.Items, all, Now));
    }

    [Fact]
    public void Used_characteristic_keeps_its_type_and_cannot_be_deleted()
    {
        var age = Definition("age", CharacteristicType.Integer);
        var all = new[] { age }.ToDictionary(d => d.Id);
        var version = AssetSchemaVersion.Draft(Type("special"), 1, [], all);
        version.SetItems([new SchemaItem(age.Id, "", 0, false, null)], all);
        version.Publish([], all, Now);

        Assert.Throws<ConflictException>(() => age.Update("Возраст", CharacteristicType.Decimal, null, CharacteristicRules.None, "лет", null, false));
        Assert.Throws<ConflictException>(age.EnsureCanBeDeleted);
        age.Update("Возраст, лет", CharacteristicType.Integer, null, new CharacteristicRules { Max = 50 }, "лет", null, false);
        Assert.Equal(50, age.Rules.Max);
    }

    [Fact]
    public void Archived_characteristic_leaves_new_drafts_but_stays_in_published_versions()
    {
        var age = Definition("age", CharacteristicType.Integer);
        var owned = Definition("owned", CharacteristicType.Boolean);
        var all = new[] { age, owned }.ToDictionary(d => d.Id);
        var type = Type("special");
        var v1 = AssetSchemaVersion.Draft(type, 1, [], all);
        v1.SetItems([new SchemaItem(age.Id, "", 0, false, null), new SchemaItem(owned.Id, "", 0, false, null)], all);
        v1.Publish([], all, Now);

        age.Archive();
        var v2 = AssetSchemaVersion.Draft(type, 2, v1.Items, all);

        Assert.Equal(2, v1.Items.Count);
        Assert.Equal(["owned"], v2.Items.Select(i => i.Code));
        Assert.Throws<DomainException>(() => v2.SetItems([new SchemaItem(age.Id, "", 0, false, null)], all));
    }

    [Theory]
    [InlineData(CharacteristicType.Boolean, "colors")]
    [InlineData(CharacteristicType.Dictionary, null)]
    public void Dictionary_is_set_only_for_dictionary_types(CharacteristicType type, string? dictionary)
    {
        Assert.Throws<DomainException>(() => CharacteristicDefinition.Create("x", "X", type, dictionary, CharacteristicRules.None, null, null, false));
    }

    [Fact]
    public void Rules_must_fit_the_type()
    {
        Assert.Throws<DomainException>(() => Definition("x", CharacteristicType.Boolean, new CharacteristicRules { Max = 1 }));
        Assert.Throws<DomainException>(() => Definition("y", CharacteristicType.Integer, new CharacteristicRules { Scale = 2 }));
        Assert.Throws<DomainException>(() => Definition("z", CharacteristicType.String, new CharacteristicRules { Pattern = "[" }));
        Assert.Throws<DomainException>(() => Definition("w", CharacteristicType.Decimal, new CharacteristicRules { Min = 5, Max = 1 }));
    }
}
