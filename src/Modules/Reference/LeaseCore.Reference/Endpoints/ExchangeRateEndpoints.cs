using FluentValidation;
using LeaseCore.Infrastructure.Web;
using LeaseCore.Reference.Contracts;
using LeaseCore.Reference.Domain;
using LeaseCore.Reference.Persistence;
using LeaseCore.Reference.Rates;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Reference.Endpoints;

public sealed record ExchangeRateRow(string CurrencyCode, DateOnly Date, decimal Rate, int Scale, RateSource Source);

public sealed record SetExchangeRateRequest(string CurrencyCode, DateOnly Date, decimal Rate, int Scale);

public sealed record ImportRatesRequest(DateOnly Date);

public sealed record ImportRatesResult(DateOnly Date, int Added, int Updated, int Unchanged);

public sealed class SetExchangeRateRequestValidator : AbstractValidator<SetExchangeRateRequest>
{
    public SetExchangeRateRequestValidator()
    {
        RuleFor(r => r.CurrencyCode).NotEmpty().Length(3);
        RuleFor(r => r.Rate).GreaterThan(0);
        RuleFor(r => r.Scale).GreaterThan(0);
    }
}

/// <summary>REF-3: rates on a date, history, manual entry and on-demand NBRB import.</summary>
internal static class ExchangeRateEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/exchange-rates").WithTags("Exchange rates");

        group.MapGet("/effective", (string currency, DateOnly date, ExchangeRateService rates, CancellationToken ct) =>
                rates.GetEffectiveAsync(currency, date, ct))
            .RequireAuthorization(Policies.Workspace);

        group.MapGet("/", async (string? currency, DateOnly? from, DateOnly? to, ReferenceDbContext db, CancellationToken ct) =>
            {
                var query = db.ExchangeRates.AsNoTracking();
                if (!string.IsNullOrWhiteSpace(currency))
                {
                    var code = currency.Trim().ToUpperInvariant();
                    query = query.Where(r => r.CurrencyCode == code);
                }

                if (from is not null)
                {
                    query = query.Where(r => r.Date >= from);
                }

                if (to is not null)
                {
                    query = query.Where(r => r.Date <= to);
                }

                return await query.OrderByDescending(r => r.Date).ThenBy(r => r.CurrencyCode).Take(500)
                    .Select(r => new ExchangeRateRow(r.CurrencyCode, r.Date, r.Rate, r.Scale, r.Source))
                    .ToListAsync(ct);
            })
            .RequireAuthorization(Policies.Staff);

        group.MapPut("/", async (SetExchangeRateRequest request, ExchangeRateService rates, ReferenceDbContext db, CancellationToken ct) =>
            {
                var rate = await rates.SetAsync(request.CurrencyCode, request.Date, request.Rate, request.Scale, RateSource.Manual, ct);
                await db.SaveChangesAsync(ct);
                return new ExchangeRateRow(rate.CurrencyCode, rate.Date, rate.Rate, rate.Scale, rate.Source);
            })
            .Validate<SetExchangeRateRequest>()
            .RequireAuthorization(Policies.ReferenceAdmin);

        group.MapPost("/import", async (ImportRatesRequest request, NbrbRateImporter importer, CancellationToken ct) =>
            {
                var import = await importer.ImportAsync(request.Date, ct);
                return new ImportRatesResult(request.Date, import.Added, import.Updated, import.Unchanged);
            })
            .RequireAuthorization(Policies.ReferenceAdmin);
    }
}
