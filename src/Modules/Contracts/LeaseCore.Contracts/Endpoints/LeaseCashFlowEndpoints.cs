using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Revisions;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using Marten;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Wolverine.Http;
using Wolverine.Marten;

namespace LeaseCore.Contracts.Endpoints;

public sealed record LeaseCashFlowYear(int FirstYear, int? LastYear, decimal Undiscounted, decimal PresentValue);

public sealed record LeaseCashFlowReport(
    string Currency, DateOnly On, int Revision, decimal Rate, decimal ScheduledPayments, decimal DiscountedPayments,
    decimal UnearnedFinanceIncome, decimal Residual, decimal DiscountedResidual, decimal DiscountedTotal,
    IReadOnlyList<LeaseCashFlowYear> Maturities);

[Tags("Contracts")]
[MartenStore(typeof(IContractsStore))]
public static class LeaseCashFlowEndpoints
{
    [WolverineGet("/api/contracts/{id:long}/lease-cash-flow")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<LeaseCashFlowReport> Preview(
        long id, DateOnly on, decimal rate, decimal residual, DateOnly? residualOn, IQuerySession session, UnitScope scope, TimeProvider clock, CancellationToken ct)
    {
        var contract = await ContractEndpoints.LoadVisibleAsync(session, scope, id, ct)
            ?? throw new NotFoundException("Договор не найден или недоступен.");
        var today = DateOnly.FromDateTime(clock.GetLocalNow().Date);
        if (on < contract.SignedOn || on > today || rate is < 0 or > 1000 || residual is < 0 or > 1_000_000_000_000m
            || residual > 0 && (residualOn is null || residualOn <= on))
            throw new DomainException("Проверьте отчётную дату, годовую ставку и будущую дату оценки остаточной стоимости.");
        var header = RevisionTimeline.Current(contract.Revisions, on);
        var revision = await session.LoadAsync<Revision>(header.Id, ct) ?? throw new NotFoundException("Редакция договора не найдена.");
        var closed = contract.ClosedOn is { } closedOn && closedOn <= on;
        var points = closed ? [] : revision.Schedule.Lines.Where(l => l.Date > on && l.Kind != ScheduleLineKind.Advance)
            .Select(l => (l.Date, Amount: l.Principal + l.Income)).ToList();
        if (closed && residual > 0)
            throw new DomainException("Для закрытого договора будущая остаточная стоимость не рассчитывается.");
        decimal PresentValue(decimal amount, DateOnly date) =>
            amount * (decimal)Math.Pow(1d + (double)rate / 100d, (on.DayNumber - date.DayNumber) / 365d);
        static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

        var maturities = new List<LeaseCashFlowYear>(6);
        var gross = 0m;
        var net = 0m;
        for (var year = 1; year <= 6; year++)
        {
            var start = on.AddYears(year - 1);
            var end = on.AddYears(year);
            var band = points.Where(l => l.Date > start && (year == 6 || l.Date <= end)).ToList();
            var undiscounted = band.Sum(l => l.Amount);
            var discounted = band.Sum(l => PresentValue(l.Amount, l.Date));
            maturities.Add(new(year, year == 6 ? null : year, Round(undiscounted), Round(discounted)));
            gross += undiscounted;
            net += discounted;
        }
        var netResidual = residual > 0 && residualOn is { } terminal ? PresentValue(residual, terminal) : 0m;
        return new(contract.Currency, on, revision.Number, rate, Round(gross), Round(net), Round(gross - net),
            residual, Round(netResidual), Round(net + netResidual), maturities);
    }
}
