using System.Text.Json.Nodes;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Contracts.Conclusion;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Schedules;
using LeaseCore.Origination.Contracts;
using LeaseCore.Parties.Contracts;
using LeaseCore.Products.Contracts;
using LeaseCore.Reference.Contracts;

namespace LeaseCore.UnitTests.Contracts;

/// <summary>E3 as the other modules answer it: two tractors of Альфа Агро from Сигма Техника, a guarantor, 30% advance.</summary>
internal static class ContractFixtures
{
    public static readonly DateOnly ApplicationDate = new(2026, 9, 20);
    public static readonly DateOnly SignedOn = new(2026, 9, 25);

    public static ApplicationForContract Application(ApplicationState status = ApplicationState.Approved) => new(
        1,
        "З-2026-000231",
        ApplicationDate,
        status,
        10,
        100,
        1,
        [Tractor(1, "green"), Tractor(7, "red")],
        new ApplicationTermsData("EUR", 36, 30, ScheduleType.Annuity, 15),
        [new ApplicationParticipantData("Guarantor", 3)],
        [new ApplicationFileData(5, "Анкета.pdf", false)],
        null,
        7,
        "hq.minsk.minsk1",
        [2]);

    public static PartySnapshot Company(long id, string name, ClientComplianceStatus compliance = ClientComplianceStatus.Approved) => new(
        id, PartyType.Organization, name, $"19123456{id}", null, new OrganizationSnapshot(name, "ooo", null), [], [], [], compliance);

    public static readonly IReadOnlyList<PartySnapshot> PartyCards =
        [Company(1, "ООО «Альфа Агро»"), Company(2, "ООО «Сигма Техника»"), Company(3, "ОАО «Омега Холдинг»")];

    public static readonly ProductVersionSummary Product = new(
        10, "agro", "Спецтехника для агро", 100, 1, true, [ClientType.Organization], [50], [], [],
        new ScheduleSettings(20, 1, [.. Enumerable.Repeat(1m, 12)]),
        new ContractSettings(ContractNumberMask.Default, 2, "PenaltiesOverdueCurrent", 0.1m),
        new DateOnly(2020, 1, 1),
        null);

    public static readonly IReadOnlyList<AssetSchemaInfo> Schemas =
    [
        new(50, "tractor", "Трактор", 60, 2,
        [
            new SchemaFieldInfo(Characteristic(1, "age", "Возраст", CharacteristicKind.Integer, null), 1, true, null, false),
            new SchemaFieldInfo(Characteristic(2, "color", "Цвет", CharacteristicKind.Dictionary, "colors"), 2, true, null, false),
        ]),
    ];

    public static ProductTermsEvaluation Evaluation() => new(
        [
            new ItemTerms(0, new EvaluatedFormula("rate", null, 12, null), Advance(10), new EvaluatedFormula("commission", null, 0, null)),
            new ItemTerms(1, new EvaluatedFormula("rate", null, 12, null), Advance(30), new EvaluatedFormula("commission", null, 0, null)),
        ],
        []);

    /// <summary>«Красный» ended before the signing date: its name comes from the application date.</summary>
    public static IReadOnlyList<DictionaryNames> Names() =>
    [
        new DictionaryNames(SignedOn, new Dictionary<string, IReadOnlyList<DictionaryEntryRef>>
        {
            ["colors"] = [new("green", "Зелёный")],
            ["legal-forms"] = [new("ooo", "Общество с ограниченной ответственностью")],
        }),
        new DictionaryNames(ApplicationDate, new Dictionary<string, IReadOnlyList<DictionaryEntryRef>>
        {
            ["colors"] = [new("green", "Зелёный (старое)"), new("red", "Красный")],
        }),
    ];

    public static ConclusionInputs Inputs() => new(Application(), Product, PartyCards, Schemas, Evaluation(), Names());

    public static PaymentSchedule Schedule(ConclusionInputs inputs) => ScheduleCalculator.Calculate(
        SnapshotBuilder.ToScheduleQuery(inputs.Application, inputs.Product, inputs.Evaluation, SignedOn), WorkingCalendar.Weekends);

    private static ApplicationItemData Tractor(int age, string color) =>
        new(50, 60, 85_000, 2, new JsonObject { ["age"] = age, ["color"] = color });

    private static EvaluatedFormula Advance(decimal value) => new("minAdvance", "if([item.chr.age] > 5, 30, 10)", value, null);

    private static CharacteristicInfo Characteristic(long id, string code, string name, CharacteristicKind kind, string? dictionary) =>
        new(id, code, name, kind, dictionary, null, null, false, false, null, null, null, null, null, null);
}
