using System.Text.Json.Nodes;
using LeaseCore.Origination.Checking;
using LeaseCore.Origination.Domain;
using LeaseCore.Products.Contracts;

namespace LeaseCore.UnitTests.Origination;

/// <summary>APP-6: what the preliminary schedule needs from the form and how it takes the product's rates.</summary>
public sealed class SchedulePreviewTests
{
    private static readonly ScheduleSettings Settings = new(20, 1, [.. Enumerable.Repeat(1m, 12)]);

    private static readonly ApplicationDocument Document = new(
        new ClientRef(1),
        [new LeaseItem(100, 5, 85_000, 2, new JsonObject()), new LeaseItem(100, 5, 65_000, 2, new JsonObject())],
        new LeaseTerms("EUR", 36, 30, ScheduleType.Seasonal, 15),
        [],
        [],
        null);

    private static ItemTerms Terms(int index, decimal? rate, string? error = null) => new(
        index, new EvaluatedFormula("rate", null, rate, error), new EvaluatedFormula("minAdvance", null, 10, null), new EvaluatedFormula("commission", null, 0, null));

    [Fact]
    public void Empty_draft_lists_what_the_schedule_needs()
    {
        var errors = new FieldErrors();

        SchedulePreview.CheckInputs(ApplicationDocument.Empty, errors);

        Assert.Equal(["client.partyId", "items", "terms.advancePercent", "terms.currency", "terms.scheduleType", "terms.termMonths"], errors.ToDictionary().Keys.Order());
    }

    [Fact]
    public void Item_without_a_cost_is_reported_under_its_path()
    {
        var errors = new FieldErrors();

        SchedulePreview.CheckInputs(Document with { Items = [new LeaseItem(100, 5, null, null, null)] }, errors);

        Assert.Equal(["items[0].cost"], errors.ToDictionary().Keys);
    }

    [Fact]
    public void Request_takes_the_rate_of_each_item_and_the_schedule_settings_of_the_product()
    {
        var errors = new FieldErrors();
        var evaluation = new ProductTermsEvaluation([Terms(0, 12), Terms(1, 14)], []);

        var request = SchedulePreview.ToRequest(Document, evaluation, Settings, new DateOnly(2026, 9, 26), errors);

        Assert.NotNull(request);
        Assert.Equal([85_000m, 65_000m], request.Items.Select(i => i.Cost));
        Assert.Equal([12m, 14m], request.Items.Select(i => i.AnnualRatePercent));
        Assert.Equal((20m, 1m, 15, ScheduleType.Seasonal), (request.VatPercent, request.BuyoutPercent, request.PaymentDay!.Value, request.Type));
    }

    [Fact]
    public void Item_without_a_rate_stops_the_preview()
    {
        var errors = new FieldErrors();
        var evaluation = new ProductTermsEvaluation([Terms(0, 12), Terms(1, null, "нет значения индекса «refinancing» на дату заявления.")], []);

        var request = SchedulePreview.ToRequest(Document, evaluation, Settings, new DateOnly(2026, 9, 26), errors);

        Assert.Null(request);
        Assert.Contains("refinancing", errors.ToDictionary()["items[1]"][0], StringComparison.Ordinal);
    }

    [Fact]
    public void Product_violations_are_warnings_without_the_rate_errors()
    {
        var evaluation = new ProductTermsEvaluation([], [
            new TermsViolation("terms.advancePercent", "Аванс по предмету 1 должен быть не меньше 30%."),
            new TermsViolation("items[0]", "Ставка: ошибка формулы."),
        ]);

        Assert.Equal(["Аванс по предмету 1 должен быть не меньше 30%."], SchedulePreview.Warnings(evaluation));
    }
}
