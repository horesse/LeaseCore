using System.Globalization;
using LeaseCore.Platform.Contracts;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Platform.Api.Domain;

/// <summary>The state of an invoice.</summary>
public enum InvoiceStatus
{
    /// <summary>Issued and waiting for the money.</summary>
    Issued,

    /// <summary>The money came.</summary>
    Paid,

    /// <summary>Cancelled by finance: issued by mistake, nothing to pay.</summary>
    Void,
}

/// <summary>A line of an invoice, BYN without VAT.</summary>
public sealed record InvoiceLine(string Text, decimal Amount);

/// <summary>Who pays a company's invoices (T7, «Плательщик»): the company's details, no person's.</summary>
public sealed record Payer(string Name, string? Unp, string? Address, string? Account, string? Email);

/// <summary>
/// A monthly invoice of a company (docs/platform.md, «Биллинг»): the plan and the bought functions for the month, the
/// pending charges (a prorated surcharge, a correction) and the overage of the month before. Lines are without VAT, the
/// VAT of 20% is added to the total once. A paid or void invoice does not change.
/// </summary>
public sealed class Invoice
{
    private readonly List<InvoiceLine> _lines = [];

    private Invoice()
    {
    }

    public long Id { get; private set; }

    /// <summary>«СЧ-2026-0371»: the year and a number of the platform's sequence.</summary>
    public string Number { get; private set; } = null!;

    public string TenantId { get; private set; } = null!;

    /// <summary>The first day of the month the invoice is for.</summary>
    public DateOnly Period { get; private set; }

    public IReadOnlyList<InvoiceLine> Lines => _lines;

    public decimal Net { get; private set; }

    public decimal Vat { get; private set; }

    public decimal Total { get; private set; }

    public DateOnly IssuedOn { get; private set; }

    public DateOnly DueOn { get; private set; }

    public InvoiceStatus Status { get; private set; }

    public DateOnly? PaidOn { get; private set; }

    /// <summary>The payment order or the bank's reference; or why the invoice was voided.</summary>
    public string? Reference { get; private set; }

    public string? ClosedBy { get; private set; }

    /// <summary>Who pays, as it was when the invoice was issued.</summary>
    public Payer? Payer { get; private set; }

    public static Invoice Issue(string number, string tenantId, DateOnly period, IReadOnlyList<InvoiceLine> lines, DateOnly issuedOn, Payer? payer)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var (net, vat, total) = Billing.Totals(lines);
        var invoice = new Invoice
        {
            Number = number,
            TenantId = tenantId,
            Period = Billing.MonthOf(period),
            Net = net,
            Vat = vat,
            Total = total,
            IssuedOn = issuedOn,
            DueOn = issuedOn.AddDays(Billing.PaymentTermDays),
            Status = InvoiceStatus.Issued,
            Payer = payer,
        };
        invoice._lines.AddRange(lines);
        return invoice;
    }

    /// <summary>Unpaid after its due day.</summary>
    public bool OverdueOn(DateOnly today) => Status == InvoiceStatus.Issued && today > DueOn;

    /// <summary>The money came on <paramref name="on"/>.</summary>
    public void Pay(DateOnly on, string? reference, string by)
    {
        if (Status != InvoiceStatus.Issued)
        {
            throw new DomainException($"Счёт {Number} уже {(Status == InvoiceStatus.Paid ? "оплачен" : "аннулирован")}.");
        }

        if (on < IssuedOn)
        {
            throw new DomainException($"Счёт {Number} выставлен {IssuedOn:dd.MM.yyyy}: оплатить его раньше нельзя.");
        }

        Status = InvoiceStatus.Paid;
        PaidOn = on;
        Reference = string.IsNullOrWhiteSpace(reference) ? null : reference.Trim();
        ClosedBy = by;
    }

    /// <summary>Issued by mistake: nothing to pay; the charges of the next invoice come from a correction.</summary>
    public void Cancel(string reason, string by)
    {
        if (Status != InvoiceStatus.Issued)
        {
            throw new DomainException($"Счёт {Number} уже {(Status == InvoiceStatus.Paid ? "оплачен" : "аннулирован")}.");
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new DomainException("Для аннулирования счёта нужна причина.");
        }

        Status = InvoiceStatus.Void;
        Reference = reason.Trim();
        ClosedBy = by;
    }

    /// <summary>What LeaseCore shows its owner about it (X2).</summary>
    public UnpaidInvoice ToUnpaid() => new(Number, Total, DueOn);
}

/// <summary>Why a charge waits for the next invoice.</summary>
public enum ChargeKind
{
    /// <summary>A surcharge for the rest of the month: a dearer plan or a bought function (W1, W8).</summary>
    Proration,

    /// <summary>A one-off discount or charge of finance, with a reason (T7, «Разовые корректировки»).</summary>
    Correction,
}

/// <summary>A sum that goes into the company's next invoice: a line of it. A correction may be negative (a discount).</summary>
public sealed class Charge
{
    private Charge()
    {
    }

    public long Id { get; private set; }

    public string TenantId { get; private set; } = null!;

    public ChargeKind Kind { get; private set; }

    public string Text { get; private set; } = null!;

    public decimal Amount { get; private set; }

    public DateTimeOffset At { get; private set; }

    public string By { get; private set; } = null!;

    /// <summary>The number of the invoice it went into; <see langword="null"/> while it waits.</summary>
    public string? InvoiceNumber { get; private set; }

    public static Charge Create(string tenantId, ChargeKind kind, string text, decimal amount, DateTimeOffset at, string by)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (amount == 0)
        {
            throw new DomainException("Сумма корректировки не может быть нулевой.");
        }

        if (kind == ChargeKind.Proration && amount < 0)
        {
            throw new DomainException("Доплата не бывает отрицательной.");
        }

        return new Charge { TenantId = tenantId, Kind = kind, Text = text.Trim(), Amount = Billing.Round(amount), At = at, By = by };
    }

    public void Billed(Invoice invoice)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        InvoiceNumber = invoice.Number;
    }
}

/// <summary>What LeaseCore measured in a company in a month: the last measurement of the month stays (docs/platform.md, «Квоты»).</summary>
public sealed class TenantUsage
{
    private TenantUsage()
    {
    }

    public string TenantId { get; private set; } = null!;

    /// <summary>The first day of the month.</summary>
    public DateOnly Month { get; private set; }

    public DateTimeOffset MeasuredAt { get; private set; }

    public Dictionary<string, long> Values { get; private set; } = [];

    public static TenantUsage Of(string tenantId, DateOnly month) => new() { TenantId = tenantId, Month = Billing.MonthOf(month) };

    /// <summary>A newer measurement; an older one that came late is ignored.</summary>
    public bool Measured(DateTimeOffset at, IReadOnlyDictionary<string, long> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (at < MeasuredAt)
        {
            return false;
        }

        MeasuredAt = at;
        Values = new Dictionary<string, long>(values, StringComparer.Ordinal);
        return true;
    }

    public long? Of(string resource) => Values.TryGetValue(resource, out var value) ? value : null;
}

/// <summary>A quota of a company and how much of it is used: a bar of T3 and of LeaseCore's «Тариф и лимиты».</summary>
public sealed record QuotaUse(string Resource, long Limit, string Kind, decimal? OveragePrice, long? Used)
{
    /// <summary>Used of the limit, in percent; <see langword="null"/> when not measured.</summary>
    public int? Percent => Used is { } used ? Billing.Percent(used, Limit) : null;
}

/// <summary>
/// The arithmetic of the platform's billing (docs/platform.md, «Биллинг»): pure functions of prices, days and usage, no
/// input or output. Money is <see cref="decimal"/>, rounded to 0.01 away from zero in the lines and the totals only.
/// </summary>
public static class Billing
{
    /// <summary>VAT of Belarus on the platform's services.</summary>
    public const decimal VatRate = 0.20m;

    /// <summary>Days to pay an invoice after it is issued.</summary>
    public const int PaymentTermDays = 10;

    /// <summary>A quota's level that gets a warning, in percent.</summary>
    public static IReadOnlyList<int> Warnings { get; } = [80, 95, 100];

    private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");

    public static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    public static DateOnly MonthOf(DateOnly day) => new(day.Year, day.Month, 1);

    public static DateOnly EndOfMonth(DateOnly day) => MonthOf(day).AddMonths(1).AddDays(-1);

    /// <summary>«октябрь 2026».</summary>
    public static string MonthName(DateOnly month) => month.ToString("MMMM yyyy", Russian);

    /// <summary>The net, the VAT of 20% on it and the total of the lines.</summary>
    public static (decimal Net, decimal Vat, decimal Total) Totals(IEnumerable<InvoiceLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var net = lines.Sum(l => Round(l.Amount));
        var vat = Round(net * VatRate);
        return (net, vat, net + vat);
    }

    /// <summary>
    /// The part of a monthly price for <paramref name="from"/> to the end of its month, both days included: 690 from the
    /// 9th of October is 690 × 23 / 31.
    /// </summary>
    public static decimal Prorate(decimal monthly, DateOnly from)
    {
        var days = DateTime.DaysInMonth(from.Year, from.Month);
        return Round(monthly * (days - from.Day + 1) / days);
    }

    /// <summary>
    /// W1: what a dearer plan or a bought function costs from <paramref name="from"/> to the end of the month already
    /// invoiced at the old price. A cheaper plan costs nothing more and returns nothing: it is cheaper from the next invoice.
    /// </summary>
    public static decimal Surcharge(decimal oldMonthly, decimal newMonthly, DateOnly from) =>
        newMonthly > oldMonthly ? Prorate(newMonthly - oldMonthly, from) : 0;

    /// <summary>How an overage is counted: per gigabyte of storage, per letter, per document, per one of the rest.</summary>
    public static long OverageUnit(string resource) => resource is QuotaResources.Storage or QuotaResources.Database ? 1L << 30 : 1;

    /// <summary>The units over the limit, a started unit counted whole.</summary>
    public static long Over(long used, long limit, long unit) => used <= limit ? 0 : (used - limit + unit - 1) / unit;

    /// <summary>The overage of a quota for a month: the units over the limit at its price. Only an overage quota has one.</summary>
    public static decimal Overage(PlanQuota quota, long used)
    {
        ArgumentNullException.ThrowIfNull(quota);
        return quota is { Kind: QuotaKinds.Overage, OveragePrice: { } price }
            ? Round(Over(used, quota.Limit, OverageUnit(quota.Resource)) * price)
            : 0;
    }

    public static int Percent(long used, long limit) => limit <= 0 ? (used > 0 ? 100 : 0) : (int)Math.Min(999, used * 100 / limit);

    /// <summary>The warning level (80, 95 or 100) a quota went up to between two measurements, or <see langword="null"/>.</summary>
    public static int? Crossed(long? before, long now, long limit)
    {
        var to = Percent(now, limit);
        var from = before is { } b ? Percent(b, limit) : 0;
        return Warnings.Where(w => from < w && to >= w).Select(w => (int?)w).LastOrDefault();
    }

    /// <summary>
    /// The lines of a company's invoice for <paramref name="month"/>: the plan and the bought functions from
    /// <paramref name="from"/> (the whole month, or the rest of it after the trial), the pending charges, and the
    /// overage of the month before when that month was invoiced too.
    /// </summary>
    public static List<InvoiceLine> Lines(
        Plan plan, IEnumerable<TenantExtra> extras, IEnumerable<QuotaExtra> quotaExtras, DateOnly month, DateOnly from, IEnumerable<Charge> charges,
        TenantUsage? previous)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(extras);
        ArgumentNullException.ThrowIfNull(quotaExtras);
        ArgumentNullException.ThrowIfNull(charges);
        var whole = from <= MonthOf(month);
        var span = whole ? MonthName(month) : $"{from:dd.MM}–{EndOfMonth(month):dd.MM.yyyy}";
        var lines = new List<InvoiceLine> { new($"Тариф «{plan.Name}», {span}", whole ? plan.MonthlyPrice : Prorate(plan.MonthlyPrice, from)) };
        foreach (var extra in extras.Where(e => e.Kind == ExtraKind.AddOn && e.MonthlyPrice is > 0))
        {
            var name = FeatureCatalog.Find(extra.Feature)?.Name ?? extra.Feature;
            lines.Add(new($"Функция «{name}», {span}", whole ? extra.MonthlyPrice!.Value : Prorate(extra.MonthlyPrice!.Value, from)));
        }

        var added = quotaExtras.ToList();
        foreach (var extra in added.Where(e => e.MonthlyPrice is > 0))
        {
            lines.Add(new(
                $"Добавка «{QuotaNames.Name(extra.Resource)}» +{QuotaNames.Amount(extra.Resource, extra.Amount)}, {span}",
                whole ? extra.MonthlyPrice!.Value : Prorate(extra.MonthlyPrice!.Value, from)));
        }

        lines.AddRange(charges.OrderBy(c => c.At).Select(c => new InvoiceLine(c.Text, c.Amount)));
        if (previous is not null)
        {
            foreach (var quota in Quotas(plan, added).Where(q => q.Kind == QuotaKinds.Overage))
            {
                if (previous.Of(quota.Resource) is { } used && Overage(quota, used) is > 0 and var amount)
                {
                    lines.Add(new(
                        string.Create(
                            Russian,
                            $"Перерасход «{QuotaNames.Name(quota.Resource)}» за {MonthName(previous.Month)}: {Over(used, quota.Limit, OverageUnit(quota.Resource))} × {quota.OveragePrice:0.00}"),
                        amount));
                }
            }
        }

        return lines;
    }

    /// <summary>A quota and its use in the last measurement of the month; the monthly counters only of this month.</summary>
    public static IReadOnlyList<QuotaUse> Use(Plan plan, IEnumerable<QuotaExtra> extras, TenantUsage? usage)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return [.. Quotas(plan, extras).Select(q => new QuotaUse(q.Resource, q.Limit, q.Kind, q.OveragePrice, usage?.Of(q.Resource)))];
    }

    /// <summary>The limits of a company: the plan's, each with the company's addition to it.</summary>
    public static IReadOnlyList<PlanQuota> Quotas(Plan plan, IEnumerable<QuotaExtra> extras)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(extras);
        var added = extras.GroupBy(e => e.Resource).ToDictionary(g => g.Key, g => g.Sum(e => e.Amount), StringComparer.Ordinal);
        return [.. plan.Quotas.Select(q => added.TryGetValue(q.Resource, out var more) ? q with { Limit = q.Limit + more } : q)];
    }
}

/// <summary>The quotas in words for the screens and the journal.</summary>
public static class QuotaNames
{
    /// <summary>An amount of the resource for a person: gigabytes of storage and the database, a count of the rest.</summary>
    public static string Amount(string resource, long amount) => resource is QuotaResources.Storage or QuotaResources.Database
        ? string.Create(CultureInfo.InvariantCulture, $"{amount / (double)(1L << 30):0.##} ГБ")
        : amount.ToString(CultureInfo.InvariantCulture);

    public static string Name(string resource) => resource switch
    {
        QuotaResources.Users => "Пользователи",
        QuotaResources.PortalAccounts => "Учётки портала",
        QuotaResources.Storage => "Хранилище файлов",
        QuotaResources.Database => "Размер базы",
        QuotaResources.ActiveContracts => "Активные договоры",
        QuotaResources.Emails => "Письма в месяц",
        QuotaResources.Prints => "Печать в месяц",
        QuotaResources.ApiCalls => "API-запросы в сутки",
        _ => resource,
    };
}
