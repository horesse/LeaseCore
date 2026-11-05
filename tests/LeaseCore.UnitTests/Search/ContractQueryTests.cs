using LeaseCore.Catalog.Contracts;
using LeaseCore.Search.Index;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Scoping;
using LeaseCore.SharedKernel.Security;

namespace LeaseCore.UnitTests.Search;

public sealed class ContractQueryTests
{
    private static readonly Dictionary<string, CharacteristicKind> Kinds = new()
    {
        ["color"] = CharacteristicKind.Dictionary,
        ["age"] = CharacteristicKind.Integer,
        ["vin"] = CharacteristicKind.String,
        ["made"] = CharacteristicKind.Date,
    };

    private static readonly Viewer Minsk1 = Reading(new UnitSet(["hq.minsk.minsk1"], []));

    private static Viewer Reading(UnitSet units, long? partner = null) =>
        new(3, "hq.minsk.minsk1", new Dictionary<string, UnitSet> { [Permissions.ContractRead] = units }, units, partner);

    [Fact]
    public void Staff_see_their_unit_and_units_below_but_not_a_unit_with_a_longer_name()
    {
        var visibility = ContractQuery.Visibility(Minsk1).ToJsonString();

        Assert.Contains("\"term\":{\"ownerUnitPath\":\"hq.minsk.minsk1\"}", visibility, StringComparison.Ordinal);
        Assert.Contains("\"prefix\":{\"ownerUnitPath\":\"hq.minsk.minsk1.\"}", visibility, StringComparison.Ordinal);
    }

    [Fact]
    public void An_employee_with_a_grant_sees_both_subtrees()
    {
        var visibility = ContractQuery.Visibility(Reading(new UnitSet(["hq.gomel", "hq.minsk.minsk1"], []))).ToJsonString();

        Assert.Contains("\"prefix\":{\"ownerUnitPath\":\"hq.gomel.\"}", visibility, StringComparison.Ordinal);
        Assert.Contains("\"prefix\":{\"ownerUnitPath\":\"hq.minsk.minsk1.\"}", visibility, StringComparison.Ordinal);
    }

    [Fact]
    public void A_role_in_a_unit_only_sees_that_unit_without_the_units_below()
    {
        var visibility = ContractQuery.Visibility(Reading(new UnitSet([], [new ExactUnit("hq.gomel", ["hq.gomel.gomel1"])]))).ToJsonString();

        Assert.Contains("\"term\":{\"ownerUnitPath\":\"hq.gomel\"}", visibility, StringComparison.Ordinal);
        Assert.DoesNotContain("prefix", visibility, StringComparison.Ordinal);
    }

    [Fact]
    public void An_employee_who_sees_no_unit_finds_nothing()
    {
        var visibility = ContractQuery.Visibility(Reading(UnitSet.Empty)).ToJsonString();

        Assert.Equal("{\"match_none\":{}}", visibility);
    }

    [Fact]
    public void Partner_sees_only_contracts_it_takes_part_in()
    {
        var visibility = ContractQuery.Visibility(Reading(UnitSet.Empty, 1001)).ToJsonString();

        Assert.Equal("{\"term\":{\"partnerIds\":1001}}", visibility);
    }

    [Fact]
    public void Visibility_filter_is_part_of_every_query()
    {
        var query = ContractQuery.Build(new ContractSearchRequest(Q: "000017"), Minsk1, Kinds);

        var filter = query["query"]!["bool"]!["filter"]!.AsArray();
        Assert.Equal(ContractQuery.Visibility(Minsk1).ToJsonString(), filter[0]!.ToJsonString());
    }

    [Fact]
    public void Characteristic_filter_is_a_nested_query_on_the_typed_field()
    {
        var query = ContractQuery.Build(
            new ContractSearchRequest(Characteristics:
            [
                new("color", FilterOperator.In, Values: ["green", "red"]),
                new("age", FilterOperator.Range, From: "5"),
                new("vin", FilterOperator.Contains, "ABC*"),
            ]),
            Minsk1,
            Kinds);

        var filters = query["query"]!["bool"]!["filter"]!.AsArray().Skip(1).Select(f => f!["nested"]!["query"]!["bool"]!["filter"]![1]!.ToJsonString()).ToList();
        Assert.Equal("{\"terms\":{\"characteristics.ref\":[\"green\",\"red\"]}}", filters[0]);
        Assert.Equal("{\"range\":{\"characteristics.num\":{\"gte\":5}}}", filters[1]);
        Assert.StartsWith("{\"wildcard\":{\"characteristics.str\":{\"value\":\"*abc", filters[2], StringComparison.Ordinal);
        Assert.DoesNotContain("abc*", filters[2], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("color", FilterOperator.Range)]
    [InlineData("made", FilterOperator.Contains)]
    [InlineData("age", FilterOperator.Contains)]
    public void Operator_that_does_not_fit_the_type_is_rejected(string code, FilterOperator op)
    {
        Assert.Throws<DomainException>(() => ContractQuery.Build(
            new ContractSearchRequest(Characteristics: [new(code, op, "1", "1", "2", ["1"])]), Minsk1, Kinds));
    }

    [Fact]
    public void Unknown_characteristic_and_unknown_sort_are_rejected()
    {
        Assert.Throws<DomainException>(() => ContractQuery.Build(new ContractSearchRequest(Characteristics: [new("nope", FilterOperator.Equals, "1")]), Minsk1, Kinds));
        Assert.Throws<DomainException>(() => ContractQuery.Build(new ContractSearchRequest(Sort: "ownerUnitPath"), Minsk1, Kinds));
    }

    [Fact]
    public void Page_size_is_capped()
    {
        var query = ContractQuery.Build(new ContractSearchRequest(Page: 3, PageSize: 5000), Minsk1, Kinds);

        Assert.Equal((400, 200), (query["from"]!.GetValue<int>(), query["size"]!.GetValue<int>()));
    }
}
