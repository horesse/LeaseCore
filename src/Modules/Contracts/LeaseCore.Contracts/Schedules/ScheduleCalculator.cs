using System.Globalization;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Products.Contracts;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Contracts.Schedules;

/// <summary>
/// SCH-1–3, SCH-5: builds a payment schedule, a pure function of the terms and the calendar.
/// <para>
/// Each item is a tranche with its own rate: advance and buyout are its cost times the percent, rounded; the rest
/// is financed. Income of a month is the balance times the annual rate / 12. Cost reimbursement is
/// <list type="bullet">
/// <item>annuity: an equal payment (reimbursement + income) that brings the balance down to the buyout;</item>
/// <item>differentiated: equal shares of the financed amount less the buyout;</item>
/// <item>seasonal: shares weighted by the coefficient of the month of the payment.</item>
/// </list>
/// Tranches are summed unrounded and rounded once per line (0.01, AwayFromZero). The rounding remainder of the cost
/// reimbursement goes into the last lease payment (SCH-3), so the lease payments and the buyout add up exactly to
/// the financed amount. VAT is charged on reimbursement plus income of every line. A payment date that falls on a
/// day off moves to the next working day (SCH-5); the amounts do not change.
/// </para>
/// </summary>
public static class ScheduleCalculator
{
    public const int MaxTermMonths = 600;

    public static PaymentSchedule Calculate(CalculateSchedule request, WorkingCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(calendar);
        Validate(request);

        var months = request.TermMonths;
        var planned = PlannedDates(request.StartDate, request.PaymentDay, months);
        var weights = Weights(request, planned);
        var tranches = request.Items.Select(i => Tranche.Of(i, request.AdvancePercent, request.BuyoutPercent)).ToList();

        var cost = tranches.Sum(t => t.Cost);
        var advance = tranches.Sum(t => t.Advance);
        var financed = tranches.Sum(t => t.Financed);
        var buyout = tranches.Sum(t => t.Buyout);

        // Unrounded reimbursement and income of every month, summed over the tranches.
        var principal = new decimal[months];
        var income = new decimal[months];
        var annuity = 0m;
        foreach (var tranche in tranches)
        {
            var balance = tranche.Financed;
            var amortized = tranche.Financed - tranche.Buyout;
            var payment = request.Type == ScheduleType.Annuity ? AnnuityPayment(tranche, months) : 0m;
            annuity += payment;
            for (var k = 0; k < months; k++)
            {
                var interest = balance * tranche.MonthlyRate;
                var reimbursement = k == months - 1
                    ? balance - tranche.Buyout
                    : request.Type == ScheduleType.Annuity ? payment - interest : amortized * weights[k];
                principal[k] += reimbursement;
                income[k] += interest;
                balance -= reimbursement;
            }
        }

        // Rounding: every line on its own, the remainder of the reimbursement into the last payment (SCH-3).
        var roundedIncome = income.Select(Round).ToArray();
        var roundedPayment = Round(annuity);
        var rounded = new decimal[months];
        for (var k = 0; k < months - 1; k++)
        {
            rounded[k] = request.Type == ScheduleType.Annuity ? Math.Max(0m, roundedPayment - roundedIncome[k]) : Round(principal[k]);
        }

        var last = months - 1;
        var expectedLast = request.Type == ScheduleType.Annuity && months > 1 ? roundedPayment - roundedIncome[last] : Round(principal[last]);
        rounded[last] = financed - buyout - rounded[..last].Sum();
        var adjustment = rounded[last] - expectedLast;

        // A remainder below zero (tiny amounts, a seasonal coefficient of zero in the last month) is taken back
        // from the payments before it, so no line reimburses a negative amount.
        for (var k = last; k > 0 && rounded[k] < 0; k--)
        {
            rounded[k - 1] += rounded[k];
            rounded[k] = 0m;
        }

        var lines = new List<ScheduleLine>(months + 2);
        var vatRate = request.VatPercent / 100m;
        var insurance = request.MonthlyInsurancePremium;
        if (insurance < 0 || insurance > 1_000_000_000m || insurance != Round(insurance))
            throw new DomainException("Страховой взнос должен быть неотрицательным, с точностью до копейки.");
        if (advance > 0)
        {
            lines.Add(Line(0, ScheduleLineKind.Advance, request.StartDate, calendar, advance, 0m, vatRate, financed));
        }

        var remaining = financed;
        for (var k = 0; k < months; k++)
        {
            remaining -= rounded[k];
            var line = Line(k + 1, ScheduleLineKind.Lease, planned[k], calendar, rounded[k], roundedIncome[k], vatRate, remaining);
            lines.Add(line with { Insurance = insurance, Total = line.Total + insurance });
        }

        if (buyout > 0)
        {
            lines.Add(Line(0, ScheduleLineKind.Buyout, planned[last], calendar, buyout, 0m, vatRate, 0m));
        }

        var payments = lines.Where(l => l.Kind != ScheduleLineKind.Advance).ToList();
        var totals = new ScheduleTotals(payments.Sum(l => l.Principal), payments.Sum(l => l.Income), payments.Sum(l => l.Vat), payments.Sum(l => l.Total));
        return new PaymentSchedule(request.Currency, request.Type, cost, advance, financed, buyout, lines, totals, adjustment);
    }

    /// <summary>Lease payment dates before SCH-5: the payment day of each month after the start, or the month's last day.</summary>
    public static IReadOnlyList<DateOnly> PlannedDates(DateOnly start, int? paymentDay, int months)
    {
        var day = paymentDay ?? start.Day;
        var first = new DateOnly(start.Year, start.Month, 1);
        return Enumerable.Range(1, months)
            .Select(k => first.AddMonths(k))
            .Select(m => new DateOnly(m.Year, m.Month, Math.Min(day, DateTime.DaysInMonth(m.Year, m.Month))))
            .ToList();
    }

    private static ScheduleLine Line(
        int number, ScheduleLineKind kind, DateOnly planned, WorkingCalendar calendar, decimal principal, decimal income, decimal vatRate, decimal balance)
    {
        var vat = Round((principal + income) * vatRate);
        return new ScheduleLine(number, kind, calendar.NextWorkingDay(planned), planned, principal, income, vat, principal + income + vat, balance);
    }

    /// <summary>Share of the reimbursement per month for the differentiated and seasonal schedules; they add up to 1.</summary>
    private static decimal[] Weights(CalculateSchedule request, IReadOnlyList<DateOnly> planned)
    {
        var months = planned.Count;
        if (request.Type != ScheduleType.Seasonal)
        {
            return Enumerable.Repeat(1m / months, months).ToArray();
        }

        var coefficients = planned.Select(d => request.SeasonalCoefficients![d.Month - 1]).ToArray();
        var sum = coefficients.Sum();
        return coefficients.Select(c => c / sum).ToArray();
    }

    /// <summary>The payment that brings the balance from the financed amount down to the buyout in <paramref name="months"/>.</summary>
    private static decimal AnnuityPayment(Tranche tranche, int months)
    {
        var r = tranche.MonthlyRate;
        if (r == 0)
        {
            return (tranche.Financed - tranche.Buyout) / months;
        }

        var growth = 1m;
        for (var k = 0; k < months; k++)
        {
            growth *= 1 + r;
        }

        // (F − B·v^n)·r / (1 − v^n) with v = 1/(1+r), multiplied through by (1+r)^n.
        return ((tranche.Financed * growth) - tranche.Buyout) * r / (growth - 1);
    }

    private static void Validate(CalculateSchedule request)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(request.Currency))
        {
            errors.Add("Не указана валюта.");
        }

        if (!Enum.IsDefined(request.Type))
        {
            errors.Add("Неизвестный тип графика.");
        }

        if (request.TermMonths is < 1 or > MaxTermMonths)
        {
            errors.Add($"Срок: от 1 до {MaxTermMonths} мес.");
        }

        if (request.PaymentDay is < 1 or > 31)
        {
            errors.Add("День платежа: от 1 до 31.");
        }

        if (request.AdvancePercent is < 0 or >= 100)
        {
            errors.Add("Аванс: от 0 до 100% стоимости, не включая 100.");
        }

        if (request.BuyoutPercent < 0 || request.AdvancePercent + request.BuyoutPercent > 100)
        {
            errors.Add("Выкупная стоимость не может быть отрицательной, а вместе с авансом больше стоимости.");
        }

        if (request.VatPercent is < 0 or > 100)
        {
            errors.Add("Ставка НДС: от 0 до 100%.");
        }

        if (request.Items.Count == 0)
        {
            errors.Add("Нет ни одного предмета лизинга.");
        }

        for (var i = 0; i < request.Items.Count; i++)
        {
            var item = request.Items[i];
            if (item.Cost <= 0)
            {
                errors.Add($"Предмет {i + 1}: стоимость должна быть больше нуля.");
            }
            else if (item.Cost != Round(item.Cost))
            {
                errors.Add($"Предмет {i + 1}: стоимость задаётся с точностью до копейки.");
            }

            if (item.AnnualRatePercent is < 0 or > 100)
            {
                errors.Add($"Предмет {i + 1}: ставка {Number(item.AnnualRatePercent)}% вне диапазона от 0 до 100%.");
            }
        }

        if (request.Type == ScheduleType.Seasonal && errors.Count == 0)
        {
            var coefficients = request.SeasonalCoefficients;
            if (coefficients is not { Count: 12 } || coefficients.Any(c => c is < 0 or > 100))
            {
                errors.Add("Сезонный график: нужны 12 коэффициентов, по одному на месяц, от 0 до 100.");
            }
            else if (PlannedDates(request.StartDate, request.PaymentDay, request.TermMonths).Sum(d => coefficients[d.Month - 1]) <= 0)
            {
                errors.Add("Сезонный график: в месяцы платежей все коэффициенты нулевые, стоимость не возмещается.");
            }
        }

        if (errors.Count > 0)
        {
            throw new DomainException($"График не построить. {string.Join(" ", errors)}");
        }
    }

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    private static string Number(decimal value) => value.ToString("0.##", CultureInfo.GetCultureInfo("ru-RU"));

    private sealed record Tranche(decimal Cost, decimal Advance, decimal Financed, decimal Buyout, decimal MonthlyRate)
    {
        public static Tranche Of(ScheduleItem item, decimal advancePercent, decimal buyoutPercent)
        {
            var advance = Round(item.Cost * advancePercent / 100m);
            var financed = item.Cost - advance;
            var buyout = Math.Min(Round(item.Cost * buyoutPercent / 100m), financed);
            return new Tranche(item.Cost, advance, financed, buyout, item.AnnualRatePercent / 1200m);
        }
    }
}
