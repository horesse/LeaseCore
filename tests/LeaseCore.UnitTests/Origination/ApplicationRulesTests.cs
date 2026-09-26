using System.Text.Json.Nodes;
using LeaseCore.Origination.Checking;
using LeaseCore.Origination.Domain;
using LeaseCore.Parties.Contracts;
using LeaseCore.Products.Contracts;

namespace LeaseCore.UnitTests.Origination;

/// <summary>APP-4, second level: required fields, parties in their roles, product violations under form paths.</summary>
public sealed class ApplicationRulesTests
{
    private static readonly ProductVersionSummary Product = new(
        1, "agro", "Спецтехника для агро", 10, 1, true, [ClientType.Organization], [100],
        [
            new FormSectionRule(ApplicationSection.Client, true),
            new FormSectionRule(ApplicationSection.Items, true),
            new FormSectionRule(ApplicationSection.Terms, true),
            new FormSectionRule(ApplicationSection.Participants, true),
            new FormSectionRule(ApplicationSection.Files, false),
        ],
        [new ExtraFieldRule("purpose", true)],
        new ScheduleSettings(20, 0, [.. Enumerable.Repeat(1m, 12)]),
        new ContractSettings(ContractNumberMask.Default, 0, "PenaltiesOverdueCurrent", 0.1m),
        new DateOnly(2020, 1, 1),
        null);

    private static readonly PartySummary Client = new(1, PartyType.Organization, "Альфа Агро", "191234567", true, false, false, ClientComplianceStatus.Approved);
    private static readonly PartySummary Supplier = new(2, PartyType.Organization, "Сигма Техника", "191234568", false, true, false, ClientComplianceStatus.NotChecked);
    private static readonly PartySummary Guarantor = new(3, PartyType.Organization, "Омега Холдинг", "191234569", true, false, false, ClientComplianceStatus.NotChecked);

    private static readonly ApplicationDocument Complete = new(
        new ClientRef(1),
        [new LeaseItem(100, 5, 85_000, 2, new JsonObject { ["age"] = 7 })],
        new LeaseTerms("EUR", 36, 30, ScheduleType.Seasonal, 15),
        [new Participant(ParticipantRole.Guarantor, 3)],
        [],
        new JsonObject { ["purpose"] = "Уборка урожая" });

    [Fact]
    public void Empty_draft_lists_every_required_field()
    {
        var errors = new FieldErrors();

        ApplicationRules.CheckCompleteness(ApplicationDocument.Empty, Product, errors);

        Assert.Equal(
            ["client.partyId", "items", "terms.currency", "terms.termMonths", "terms.advancePercent", "terms.scheduleType", "terms.paymentDay", "participants", "extra.purpose"],
            errors.ToDictionary().Keys);
    }

    [Fact]
    public void Complete_document_has_no_errors()
    {
        var errors = new FieldErrors();

        ApplicationRules.CheckCompleteness(Complete, Product, errors);

        Assert.Equal(0, errors.Count);
    }

    [Fact]
    public void Item_errors_point_at_the_item_field()
    {
        var errors = new FieldErrors();
        var document = Complete with { Items = [new LeaseItem(999, 5, 10.001m, null, null), new LeaseItem(null, null, null, null, null)] };

        ApplicationRules.CheckCompleteness(document, Product, errors);

        Assert.Equal(["items[0].assetTypeId", "items[0].cost", "items[1].assetTypeId", "items[1].cost"], errors.ToDictionary().Keys);
    }

    [Fact]
    public void Parties_must_hold_the_role_of_their_place()
    {
        var errors = new FieldErrors();
        var document = Complete with
        {
            Client = new ClientRef(2),
            Items = [new LeaseItem(100, 5, 85_000, 1, null)],
            Participants = [new Participant(ParticipantRole.Agent, 1), new Participant(ParticipantRole.Guarantor, 404)],
        };

        ApplicationRules.CheckParties(document, Product, [Client, Supplier], errors);

        var result = errors.ToDictionary();
        Assert.Contains("нет роли «Клиент»", result["client.partyId"][0], StringComparison.Ordinal);
        Assert.Contains("не партнёр-поставщик", result["items[0].supplierId"][0], StringComparison.Ordinal);
        Assert.Contains("не партнёр-агент", result["participants[0].partyId"][0], StringComparison.Ordinal);
        Assert.Equal("Лицо не найдено или недоступно.", result["participants[1].partyId"][0]);
    }

    [Fact]
    public void Client_of_a_type_the_product_does_not_serve_is_an_error()
    {
        var errors = new FieldErrors();
        var person = Client with { Type = PartyType.Individual };

        ApplicationRules.CheckParties(Complete, Product, [person, Supplier, Guarantor], errors);

        Assert.Equal(["client.partyId"], errors.ToDictionary().Keys);
    }

    [Fact]
    public void Product_terms_wait_for_complete_terms_and_items()
    {
        var incomplete = Complete with { Terms = Complete.Terms! with { AdvancePercent = null } };

        Assert.Null(ApplicationRules.ToProductTerms(incomplete, new DateOnly(2026, 9, 26), Client));
        Assert.Null(ApplicationRules.ToProductTerms(Complete, new DateOnly(2026, 9, 26), null));
        var terms = ApplicationRules.ToProductTerms(Complete, new DateOnly(2026, 9, 26), Client)!;
        Assert.Equal((ClientType.Organization, 30m, 85_000m), (terms.ClientType, terms.AdvancePercent, terms.Items.Single().Cost));
    }

    [Fact]
    public void Product_violations_keep_their_paths_and_the_client_type_goes_to_the_client_field()
    {
        var errors = new FieldErrors();
        var evaluation = new ProductTermsEvaluation(
            [],
            [new TermsViolation("items[0]", "Для техники старше 5 лет аванс не меньше 30%.", "old"), new TermsViolation("client.type", "Не тот тип.")]);

        ApplicationRules.AddViolations(evaluation, errors);

        Assert.Equal(["items[0]", "client.partyId"], errors.ToDictionary().Keys);
    }
}
