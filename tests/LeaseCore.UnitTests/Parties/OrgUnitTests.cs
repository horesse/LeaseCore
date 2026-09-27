using LeaseCore.Parties.Domain;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.UnitTests.Parties;

/// <summary>ORG-1: the unit path is the parent's path plus the unit code.</summary>
public sealed class OrgUnitTests
{
    private static readonly DateOnly Opened = new(2020, 1, 1);

    [Fact]
    public void Child_path_extends_parent_path()
    {
        var hq = OrgUnit.CreateRoot("hq", "Головной офис", Opened);
        var minsk = hq.CreateChild("minsk", "Минский регион", Opened);
        var branch = minsk.CreateChild("minsk1", "Минск-1", Opened);

        Assert.Equal("hq.minsk.minsk1", branch.Path.ToString());
        Assert.Equal(3, branch.Depth);
    }

    [Theory]
    [InlineData("Minsk")]
    [InlineData("1minsk")]
    [InlineData("minsk-1")]
    [InlineData("")]
    public void Code_must_be_an_ltree_label(string code)
    {
        Assert.Throws<DomainException>(() => OrgUnit.CreateRoot(code, "Головной офис", Opened));
    }

    [Fact]
    public void Closed_unit_is_active_until_the_day_before_closing()
    {
        var unit = OrgUnit.CreateRoot("hq", "Головной офис", Opened);
        unit.Close(new DateOnly(2026, 1, 1));

        Assert.True(unit.IsActiveOn(new DateOnly(2025, 12, 31)));
        Assert.False(unit.IsActiveOn(new DateOnly(2026, 1, 1)));
    }

    [Fact]
    public void Change_keeps_the_period_within_the_parent_and_around_the_children()
    {
        var hq = OrgUnit.CreateRoot("hq", "Головной офис", Opened);
        var minsk = hq.CreateChild("minsk", "Минский регион", Opened);
        var branch = minsk.CreateChild("minsk1", "Минск-1", new DateOnly(2021, 1, 1));
        var closing = new DateOnly(2026, 1, 1);

        Assert.Throws<DomainException>(() => hq.Change("Головной офис", Opened, closing, null, [minsk]));
        Assert.Throws<DomainException>(() => minsk.Change("Минск", Opened, closing, hq, [branch]));
        Assert.Throws<DomainException>(() => minsk.Change("Минск", new DateOnly(2022, 1, 1), null, hq, [branch]));
        Assert.Throws<DomainException>(() => minsk.Change("Минск", new DateOnly(2019, 1, 1), null, hq, [branch]));

        branch.Change("Минск-1", new DateOnly(2021, 1, 1), closing, minsk, []);
        minsk.Change(" Минск ", Opened, closing, hq, [branch]);

        Assert.Equal(("Минск", (DateOnly?)closing), (minsk.Name, minsk.ValidTo));
        Assert.Throws<DomainException>(() => branch.Change("Минск-1", new DateOnly(2021, 1, 1), null, minsk, []));
    }
}
