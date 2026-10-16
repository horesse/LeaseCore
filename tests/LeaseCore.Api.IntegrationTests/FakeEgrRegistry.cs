using LeaseCore.Parties.Egr;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// The state register for the tests: egr.gov.by is not reachable from them. Any UNP starting with «1» is a registered
/// organization named after it; any other is unknown to the register.
/// </summary>
internal sealed class FakeEgrRegistry : IEgrRegistry
{
    public Task<EgrRecord?> FindAsync(string unp, CancellationToken ct) => Task.FromResult(
        unp.StartsWith('1')
            ? new EgrRecord(
                unp, false, "Действующий", $"Общество с ограниченной ответственностью «ЕГР {unp}»", $"ООО «ЕГР {unp}»",
                "Общество с ограниченной ответственностью", new DateOnly(2016, 4, 18), "Минский горисполком", "220004", "Минск",
                "пр-т Независимости, д. 117", "46690 · Оптовая торговля прочими машинами и оборудованием")
            : null);
}
