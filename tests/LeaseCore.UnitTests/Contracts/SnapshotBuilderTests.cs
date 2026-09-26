using LeaseCore.Contracts.Conclusion;
using LeaseCore.Contracts.Domain;
using LeaseCore.Origination.Contracts;
using LeaseCore.Parties.Contracts;
using LeaseCore.Products.Contracts;
using LeaseCore.SharedKernel.Errors;
using static LeaseCore.UnitTests.Contracts.ContractFixtures;

namespace LeaseCore.UnitTests.Contracts;

/// <summary>CTR-1, FRM-8: what a contract is concluded from and what its first revision keeps.</summary>
public sealed class SnapshotBuilderTests
{
    private static readonly DateOnly Today = new(2026, 9, 26);

    [Fact]
    public void Approved_application_of_an_approved_client_can_be_concluded()
    {
        Assert.Empty(SnapshotBuilder.Check(Application(), PartyCards[0], SignedOn, Today));
    }

    [Theory]
    [InlineData(ApplicationState.UnderReview, "только из одобренного")]
    [InlineData(ApplicationState.Contracted, "уже заключён")]
    public void Only_an_approved_application_is_concluded(ApplicationState status, string problem)
    {
        Assert.Contains(SnapshotBuilder.Check(Application(status), PartyCards[0], SignedOn, Today), p => p.Contains(problem, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(ClientComplianceStatus.NotChecked, "не проверен")]
    [InlineData(ClientComplianceStatus.ManualReview, "на ручной проверке")]
    [InlineData(ClientComplianceStatus.Rejected, "отклонён")]
    public void Client_must_pass_compliance(ClientComplianceStatus compliance, string problem)
    {
        var client = Company(1, "ООО «Альфа Агро»", compliance);

        Assert.Contains(SnapshotBuilder.Check(Application(), client, SignedOn, Today), p => p.Contains(problem, StringComparison.Ordinal));
    }

    [Fact]
    public void Signing_date_is_between_the_application_and_today()
    {
        Assert.Contains(SnapshotBuilder.Check(Application(), PartyCards[0], ApplicationDate.AddDays(-1), Today), p => p.Contains("раньше даты заявления", StringComparison.Ordinal));
        Assert.Contains(SnapshotBuilder.Check(Application(), PartyCards[0], Today.AddDays(1), Today), p => p.Contains("в будущем", StringComparison.Ordinal));
    }

    [Fact]
    public void Snapshot_names_the_parties_and_each_characteristic()
    {
        var inputs = Inputs();

        var snapshot = SnapshotBuilder.Build(inputs, Schedule(inputs), SignedOn);

        Assert.Equal(("ООО «Альфа Агро»", "Общество с ограниченной ответственностью"), (snapshot.Client.Party.DisplayName, snapshot.Client.LegalFormName));
        Assert.Equal(("Поручитель", "ОАО «Омега Холдинг»"), (snapshot.Participants[0].RoleName, snapshot.Participants[0].Card.Party.DisplayName));
        Assert.Equal("ООО «Сигма Техника»", Assert.Single(snapshot.Suppliers).Party.DisplayName);
        Assert.Equal(("Трактор", 2), (snapshot.Items[0].AssetTypeName, snapshot.Items[0].SchemaVersion));
        Assert.Equal(["Возраст", "Цвет"], snapshot.Items[0].Characteristics.Select(c => c.Name));
        Assert.Equal("Анкета.pdf", Assert.Single(snapshot.Files).Name);
    }

    [Fact]
    public void Dictionary_names_are_taken_on_the_signing_date_and_recorded_as_used()
    {
        var inputs = Inputs();

        var snapshot = SnapshotBuilder.Build(inputs, Schedule(inputs), SignedOn);

        Assert.Equal("Зелёный", snapshot.Items[0].Characteristics[1].Display);
        Assert.Equal("Красный", snapshot.Items[1].Characteristics[1].Display);
        Assert.Contains(new DictionaryValue("colors", "green", "Зелёный", SignedOn), snapshot.Dictionaries);
        Assert.Contains(new DictionaryValue("colors", "red", "Красный", ApplicationDate), snapshot.Dictionaries);
        Assert.Contains(snapshot.Dictionaries, d => d is { DictionaryCode: "legal-forms", Code: "ooo" });
        Assert.Equal(snapshot.Dictionaries.Count, snapshot.Dictionaries.DistinctBy(d => (d.DictionaryCode, d.Code)).Count());
    }

    [Fact]
    public void Formulas_keep_the_expression_next_to_the_result()
    {
        var inputs = Inputs();

        var snapshot = SnapshotBuilder.Build(inputs, Schedule(inputs), SignedOn);

        Assert.Equal(("if([item.chr.age] > 5, 30, 10)", 30m), (snapshot.Items[1].MinAdvance.Expression, snapshot.Items[1].MinAdvance.Value));
        Assert.Equal((12m, (string?)null), (snapshot.Items[0].Rate.Value, snapshot.Items[0].Rate.Expression));
    }

    [Fact]
    public void Schedule_starts_on_the_signing_date_and_finances_cost_less_advance()
    {
        var inputs = Inputs();

        var schedule = Schedule(inputs);
        var snapshot = SnapshotBuilder.Build(inputs, schedule, SignedOn);

        Assert.Equal(SignedOn, schedule.Lines[0].PlannedDate);
        Assert.Equal((119_000m, 119_000m), (schedule.Financed, snapshot.Financed));
        Assert.Equal((1m, 2m), (snapshot.Terms.BuyoutPercent, snapshot.Terms.ExchangeRateMarkupPercent));
        Assert.Null(snapshot.Terms.SeasonalCoefficients);
    }

    [Fact]
    public void Terms_the_product_now_rejects_stop_the_conclusion()
    {
        var evaluation = new ProductTermsEvaluation(Evaluation().Items, [new TermsViolation("terms.advancePercent", "Аванс не меньше 40%.")]);

        var error = Assert.Throws<DomainValidationException>(() => SnapshotBuilder.ToScheduleQuery(Application(), Product, evaluation, SignedOn));

        Assert.Contains("terms.advancePercent", error.Errors.Keys);
    }

    [Fact]
    public void Invisible_party_stops_the_snapshot()
    {
        var inputs = Inputs() with { Parties = [PartyCards[0], PartyCards[1]] };

        Assert.Throws<DomainException>(() => SnapshotBuilder.Build(inputs, Schedule(inputs), SignedOn));
    }
}
