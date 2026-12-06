using System.Globalization;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Contracts.Revisions;

/// <summary>
/// SCH-7: an individual schedule. The manager sets the cost reimbursement of each lease payment from the effective
/// date by hand; the total is controlled: the manual amounts must add up to exactly the cost left to reimburse before
/// the buyout, to the cent. The income of each line follows the new balance at the rate the calculated line had, so
/// the rates of the revision still hold; VAT and totals are recomputed per line. Lines before the date, the advance
/// and the buyout stay as they are. A pure function, no I/O.
/// </summary>
public static class IndividualSchedule
{
    /// <summary>The field the form shows the total-control error under.</summary>
    public const string ErrorKey = "terms.manualPrincipal";

    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    /// <param name="calculated">The schedule as the calculator built it for the revision (<see cref="RevisionSchedule.Rebuild"/>).</param>
    /// <param name="manual">The reimbursement of every lease payment due on or after <paramref name="effectiveFrom"/>, by payment number.</param>
    public static PaymentSchedule Apply(PaymentSchedule calculated, DateOnly effectiveFrom, IReadOnlyList<ManualPrincipal> manual, decimal vatPercent)
    {
        ArgumentNullException.ThrowIfNull(calculated);
        ArgumentNullException.ThrowIfNull(manual);
        var editable = Editable(calculated, effectiveFrom);
        var target = Target(calculated, effectiveFrom);
        var byNumber = manual.GroupBy(m => m.Number).ToDictionary(g => g.Key, g => g.Last().Principal);

        var missing = editable.Where(l => !byNumber.ContainsKey(l.Number)).Select(l => l.Number).ToList();
        var unknown = byNumber.Keys.Where(n => editable.All(l => l.Number != n)).Order().ToList();
        if (missing.Count > 0 || unknown.Count > 0)
        {
            throw Invalid(missing.Count > 0
                ? $"Укажите возмещение для каждого платежа с {effectiveFrom:dd.MM.yyyy}: нет платежей № {string.Join(", ", missing)}."
                : $"Платежей № {string.Join(", ", unknown)} в графике с {effectiveFrom:dd.MM.yyyy} нет: пересчитайте график после смены срока или даты.");
        }

        if (byNumber.Values.Any(p => p < 0 || p != Round(p)))
        {
            throw Invalid("Возмещение платежа: не меньше нуля, с точностью до копейки.");
        }

        var sum = editable.Sum(l => byNumber[l.Number]);
        if (sum != target)
        {
            var gap = target - sum;
            throw Invalid(string.Create(
                Ru, $"Сумма возмещения {sum:#,0.00} {calculated.Currency}, а осталось возместить {target:#,0.00}: {(gap > 0 ? "не хватает" : "лишние")} {Math.Abs(gap):#,0.00}."));
        }

        var vatRate = vatPercent / 100m;
        var balance = editable.Count == 0 ? 0m : editable[0].Balance + editable[0].Principal;
        var replaced = new Dictionary<ScheduleLine, ScheduleLine>(ReferenceEqualityComparer.Instance);
        foreach (var line in editable)
        {
            var before = line.Balance + line.Principal;
            var monthlyRate = before == 0 ? 0m : line.Income / before;
            var principal = byNumber[line.Number];
            var income = Round(balance * monthlyRate);
            var vat = Round((principal + income) * vatRate);
            balance -= principal;
            replaced[line] = line with { Principal = principal, Income = income, Vat = vat, Total = principal + income + vat + line.Insurance, Balance = balance };
        }

        var lines = calculated.Lines.Select(l => replaced.TryGetValue(l, out var r) ? r : l).ToList();
        var payments = lines.Where(l => l.Kind != ScheduleLineKind.Advance).ToList();
        var totals = new ScheduleTotals(payments.Sum(l => l.Principal), payments.Sum(l => l.Income), payments.Sum(l => l.Vat), payments.Sum(l => l.Total));
        return calculated with { Lines = lines, Totals = totals, RoundingAdjustment = 0m };
    }

    /// <summary>The lease payments the manager may set: those due on or after <paramref name="effectiveFrom"/>.</summary>
    public static IReadOnlyList<ScheduleLine> Editable(PaymentSchedule schedule, DateOnly effectiveFrom)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        var inherited = RevisionSchedule.Inherited(schedule, effectiveFrom).ToHashSet(ReferenceEqualityComparer.Instance);
        return schedule.Lines.Where(l => l.Kind == ScheduleLineKind.Lease && !inherited.Contains(l)).OrderBy(l => l.Number).ToList();
    }

    /// <summary>What the editable payments must reimburse together: the financed amount less the inherited payments and the buyout.</summary>
    public static decimal Target(PaymentSchedule schedule, DateOnly effectiveFrom)
    {
        ArgumentNullException.ThrowIfNull(schedule);
        return Editable(schedule, effectiveFrom).Sum(l => l.Principal);
    }

    private static DomainValidationException Invalid(string message) =>
        new("График не сохранён: проверьте итог.", new Dictionary<string, string[]> { [ErrorKey] = [message] });

    private static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
