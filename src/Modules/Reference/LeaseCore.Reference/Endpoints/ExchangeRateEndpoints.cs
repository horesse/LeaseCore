using System.Security.Claims;
using FluentValidation;
using LeaseCore.Documents;
using LeaseCore.Infrastructure.Web;
using LeaseCore.Reference.Contracts;
using LeaseCore.Reference.Domain;
using LeaseCore.Reference.Persistence;
using LeaseCore.Reference.Rates;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Reference.Endpoints;

/// <param name="CurrencyName">As the dictionary «Валюты» names it; the code when it does not.</param>
/// <param name="Change">Design R1, «К прошлому дню»: BYN for <see cref="Scale"/> units against the previous rate; none for the first.</param>
/// <param name="EnteredBy">Who entered a manual rate.</param>
/// <param name="Note">Why a manual rate was entered.</param>
public sealed record ExchangeRateRow(
    string CurrencyCode, string CurrencyName, DateOnly Date, decimal Rate, int Scale, decimal? Change, RateSource Source, string? EnteredBy, string? Note);

public sealed record ExchangeRatesPage(IReadOnlyList<ExchangeRateRow> Items, int Total);

/// <param name="Note">Design R1, «Основание»: why the rate is entered by hand.</param>
public sealed record SetExchangeRateRequest(string CurrencyCode, DateOnly Date, decimal Rate, int Scale, string? Note = null);

public sealed record ImportRatesRequest(DateOnly Date);

public sealed record ImportRatesResult(DateOnly Date, int Added, int Updated, int Unchanged);

public sealed class SetExchangeRateRequestValidator : AbstractValidator<SetExchangeRateRequest>
{
    public SetExchangeRateRequestValidator()
    {
        RuleFor(r => r.CurrencyCode).NotEmpty().Length(3);
        RuleFor(r => r.Rate).GreaterThan(0);
        RuleFor(r => r.Scale).GreaterThan(0);
        RuleFor(r => r.Note).MaximumLength(500);
    }
}

/// <summary>REF-3, design R1: rates on a date and by days, manual entry, on-demand NBRB import and the export to Excel.</summary>
[Tags("Exchange rates")]
public static class ExchangeRateEndpoints
{
    private const int PageSize = 50;

    private static readonly XlsxExport<ExchangeRateRow> Export = new XlsxExport<ExchangeRateRow>()
        .Column("Дата", r => r.Date, XlsxFormat.Date, 12)
        .Column("Код", r => r.CurrencyCode, width: 8)
        .Column("Валюта", r => r.CurrencyName, width: 24)
        .Column("Единиц", r => r.Scale, XlsxFormat.Integer, 10)
        .Column("Курс, BYN", r => r.Rate, width: 12)
        .Column("К прошлому дню", r => r.Change, width: 14)
        .Column("Источник", r => r.Source, s => s == RateSource.Nbrb ? "НБ РБ" : "Вручную", width: 12)
        .Column("Кто ввёл", r => r.EnteredBy, width: 24)
        .Column("Основание", r => r.Note, width: 40);

    [NonTransactional]
    [WolverineGet("/api/exchange-rates/effective")]
    [Authorize(Policy = Policies.Workspace)]
    public static Task<ExchangeRateDto> Effective(
        string currency, DateOnly date, ExchangeRateService rates, CancellationToken ct) =>
        rates.GetEffectiveAsync(currency, date, ct);

    /// <summary>Design R1, «На дату»: per currency the rate in force on the date (the latest on or before it).</summary>
    [NonTransactional]
    [WolverineGet("/api/exchange-rates/on")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<List<ExchangeRateRow>> OnDate(
        DateOnly date, string? q, RateSource? source, ReferenceDbContext db, TimeProvider clock, CancellationToken ct) =>
        await OnDateAsync(date, q, source, db, clock, ct);

    /// <summary>Design R1, «История»: the rates of the days of the period, newest first, a page at a time.</summary>
    [NonTransactional]
    [WolverineGet("/api/exchange-rates")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<ExchangeRatesPage> List(
        string? currency, string? q, RateSource? source, DateOnly? from, DateOnly? to, int? page, ReferenceDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var names = await NamesAsync(db, clock, ct);
        var query = Filter(db.ExchangeRates.AsNoTracking(), currency, q, source, names);
        if (from is not null)
        {
            query = query.Where(r => r.Date >= from);
        }

        if (to is not null)
        {
            query = query.Where(r => r.Date <= to);
        }

        var total = await query.CountAsync(ct);
        var rows = await Rows(db, query.OrderByDescending(r => r.Date).ThenBy(r => r.CurrencyCode).Skip((Math.Max(page ?? 1, 1) - 1) * PageSize).Take(PageSize))
            .ToListAsync(ct);
        return new ExchangeRatesPage([.. rows.Select(r => r.Row(names))], total);
    }

    /// <summary>Design R1, «Экспорт в Excel»: the rows of the view as the page shows them, all pages of the history.</summary>
    [NonTransactional]
    [WolverineGet("/api/exchange-rates/export")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<IResult> ExportRates(
        DateOnly? date, string? q, RateSource? source, DateOnly? from, DateOnly? to, ReferenceDbContext db, HttpContext http, TimeProvider clock, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(clock.GetLocalNow().Date);
        if (date is { } on)
        {
            return Export.File(http, $"Курсы валют на {on:dd.MM.yyyy}", await OnDateAsync(on, q, source, db, clock, ct), today);
        }

        var names = await NamesAsync(db, clock, ct);
        var query = Filter(db.ExchangeRates.AsNoTracking(), null, q, source, names);
        if (from is not null)
        {
            query = query.Where(r => r.Date >= from);
        }

        if (to is not null)
        {
            query = query.Where(r => r.Date <= to);
        }

        var rows = await Rows(db, query.OrderByDescending(r => r.Date).ThenBy(r => r.CurrencyCode).Take(XlsxExport<ExchangeRateRow>.MaxRows)).ToListAsync(ct);
        return Export.File(http, "Курсы валют", rows.Select(r => r.Row(names)), today);
    }

    [WolverinePut("/api/exchange-rates")]
    [Authorize(Policy = Policies.ReferenceWrite)]
    public static async Task<ExchangeRateRow> Set(
        SetExchangeRateRequest request, ExchangeRateService rates, ReferenceDbContext db, ClaimsPrincipal user, TimeProvider clock, CancellationToken ct)
    {
        var by = user.FindFirst("name")?.Value ?? user.Identity?.Name;
        var rate = await rates.SetAsync(request.CurrencyCode, request.Date, request.Rate, request.Scale, RateSource.Manual, ct, request.Note, by);
        await db.SaveChangesAsync(ct);
        var names = await NamesAsync(db, clock, ct);
        return new ExchangeRateRow(rate.CurrencyCode, names.GetValueOrDefault(rate.CurrencyCode, rate.CurrencyCode), rate.Date, rate.Rate, rate.Scale, null, rate.Source, rate.EnteredBy, rate.Note);
    }

    [WolverinePost("/api/exchange-rates/import")]
    [Authorize(Policy = Policies.ReferenceWrite)]
    public static async Task<ImportRatesResult> Import(
        ImportRatesRequest request, NbrbRateImporter importer, CancellationToken ct)
    {
        var import = await importer.ImportAsync(request.Date, ct);
        return new ImportRatesResult(request.Date, import.Added, import.Updated, import.Unchanged);
    }

    private static async Task<List<ExchangeRateRow>> OnDateAsync(DateOnly date, string? q, RateSource? source, ReferenceDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var names = await NamesAsync(db, clock, ct);
        var rates = db.ExchangeRates.AsNoTracking().Where(r => r.Date <= date);
        var latest = rates.Where(r => !rates.Any(o => o.CurrencyCode == r.CurrencyCode && o.Date > r.Date));
        var rows = await Rows(db, Filter(latest, null, q, source, names).OrderBy(r => r.CurrencyCode)).ToListAsync(ct);
        return [.. rows.Select(r => r.Row(names))];
    }

    // The code or the name of the currency contains the text; the names are few, so they are matched here.
    private static IQueryable<ExchangeRate> Filter(IQueryable<ExchangeRate> query, string? currency, string? q, RateSource? source, IReadOnlyDictionary<string, string> names)
    {
        if (!string.IsNullOrWhiteSpace(currency))
        {
            var code = currency.Trim().ToUpperInvariant();
            query = query.Where(r => r.CurrencyCode == code);
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var text = q.Trim();
            var byName = names.Where(n => n.Value.Contains(text, StringComparison.CurrentCultureIgnoreCase)).Select(n => n.Key).ToList();
            var upper = text.ToUpperInvariant();
            query = query.Where(r => r.CurrencyCode.Contains(upper) || byName.Contains(r.CurrencyCode));
        }

        if (source is not null)
        {
            query = query.Where(r => r.Source == source);
        }

        return query;
    }

    private static IQueryable<RateWithPrevious> Rows(ReferenceDbContext db, IQueryable<ExchangeRate> query) =>
        query.Select(r => new RateWithPrevious(
            r.CurrencyCode, r.Date, r.Rate, r.Scale, r.Source, r.EnteredBy, r.Note,
            db.ExchangeRates.Where(p => p.CurrencyCode == r.CurrencyCode && p.Date < r.Date).OrderByDescending(p => p.Date).Select(p => (decimal?)(p.Rate / p.Scale)).FirstOrDefault()));

    private static async Task<Dictionary<string, string>> NamesAsync(ReferenceDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(clock.GetLocalNow().Date);
        var rows = await db.Entries.AsNoTracking()
            .Where(e => db.Dictionaries.Any(d => d.Id == e.DictionaryId && d.Code == "currencies") && e.ValidFrom <= today && (e.ValidTo == null || today < e.ValidTo))
            .Select(e => new { e.Code, e.Name })
            .ToListAsync(ct);
        return rows.GroupBy(r => r.Code).ToDictionary(g => g.Key, g => g.First().Name);
    }

    private sealed record RateWithPrevious(
        string CurrencyCode, DateOnly Date, decimal Rate, int Scale, RateSource Source, string? EnteredBy, string? Note, decimal? PreviousPerUnit)
    {
        public ExchangeRateRow Row(IReadOnlyDictionary<string, string> names) => new(
            CurrencyCode, names.GetValueOrDefault(CurrencyCode, CurrencyCode), Date, Rate, Scale,
            PreviousPerUnit is { } previous ? Rate - Math.Round(previous * Scale, 4, MidpointRounding.AwayFromZero) : null,
            Source, EnteredBy, Note);
    }
}
