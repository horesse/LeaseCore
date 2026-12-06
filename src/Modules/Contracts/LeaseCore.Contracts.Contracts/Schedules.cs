using LeaseCore.Products.Contracts;

namespace LeaseCore.Contracts.Contracts;

/// <summary>
/// SCH-1–3, SCH-5: query (Wolverine mediator) that builds a payment schedule. Nothing is stored: an application
/// shows it as a preliminary calculation (APP-6), a contract revision will store it (SCH-4).
/// </summary>
/// <param name="StartDate">The date the schedule starts from: the advance falls on it, lease payments follow monthly.</param>
/// <param name="PaymentDay">Day of month of the lease payments; <c>null</c> takes the day of <paramref name="StartDate"/>.</param>
/// <param name="AdvancePercent">Advance as a share of each item's cost, percent.</param>
/// <param name="BuyoutPercent">Buyout (residual) value as a share of each item's cost, percent; paid with the last payment.</param>
/// <param name="VatPercent">VAT charged on every line, percent of cost reimbursement plus income.</param>
/// <param name="SeasonalCoefficients">Seasonal schedule only: 12 weights of cost reimbursement, January to December.</param>
/// <param name="Items">One entry per leased item: its cost and annual rate, which the product may set per item (FRM-6).</param>
public sealed record CalculateSchedule(
    string Currency,
    ScheduleType Type,
    DateOnly StartDate,
    int TermMonths,
    int? PaymentDay,
    decimal AdvancePercent,
    decimal BuyoutPercent,
    decimal VatPercent,
    IReadOnlyList<decimal>? SeasonalCoefficients,
    IReadOnlyList<ScheduleItem> Items,
    decimal MonthlyInsurancePremium = 0);

/// <param name="Cost">Item cost in the schedule currency.</param>
/// <param name="AnnualRatePercent">Annual rate of the lessor's income, percent: 12 means 12% a year.</param>
public sealed record ScheduleItem(decimal Cost, decimal AnnualRatePercent);

/// <summary>SCH-2 kinds of schedule lines (PAY-1 will turn them into charges).</summary>
public enum ScheduleLineKind
{
    Advance = 1,
    Lease,
    Buyout,
}

/// <summary>
/// SCH-2: one line of the schedule. Amounts are rounded to 0.01. <see cref="Principal"/> is the cost
/// reimbursement, <see cref="Income"/> the lessor's income, <see cref="Balance"/> the cost left to reimburse
/// after the line.
/// </summary>
/// <param name="Number">Number of a lease payment (1..term); 0 for the advance and the buyout.</param>
/// <param name="PlannedDate">SCH-5: the date before it was moved off a day off; equals <paramref name="Date"/> when it was not moved.</param>
public sealed record ScheduleLine(
    int Number,
    ScheduleLineKind Kind,
    DateOnly Date,
    DateOnly PlannedDate,
    decimal Principal,
    decimal Income,
    decimal Vat,
    decimal Total,
    decimal Balance,
    decimal Insurance = 0);

/// <summary>
/// A payment schedule. SCH-3: the cost reimbursement of the lease payments and the buyout adds up exactly to
/// <see cref="Financed"/>, and <see cref="Advance"/> plus <see cref="Financed"/> is exactly <see cref="Cost"/>.
/// </summary>
/// <param name="RoundingAdjustment">What rounding moved into the last lease payment's cost reimbursement.</param>
public sealed record PaymentSchedule(
    string Currency,
    ScheduleType Type,
    decimal Cost,
    decimal Advance,
    decimal Financed,
    decimal Buyout,
    IReadOnlyList<ScheduleLine> Lines,
    ScheduleTotals Totals,
    decimal RoundingAdjustment);

/// <summary>Sums of the lease payments and the buyout, without the advance: <see cref="Principal"/> is the financed amount.</summary>
public sealed record ScheduleTotals(decimal Principal, decimal Income, decimal Vat, decimal Total);
