using FluentValidation;
using LeaseCore.Infrastructure.Jobs;
using LeaseCore.Infrastructure.Messaging;
using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Reference.Calendar;
using LeaseCore.Reference.Contracts;
using LeaseCore.Reference.Endpoints;
using LeaseCore.Reference.Indexes;
using LeaseCore.Reference.Persistence;
using LeaseCore.Reference.Rates;
using LeaseCore.Reference.Seeding;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace LeaseCore.Reference;

/// <summary>Справочники НСИ, курсы валют, индексы, календарь (REF-*).</summary>
public static class ReferenceModule
{
    /// <summary>PostgreSQL schema owned by this module.</summary>
    public const string Schema = "reference";

    public static IHostApplicationBuilder AddReferenceModule(this IHostApplicationBuilder builder)
    {
        builder.AddModuleDbContext<ReferenceDbContext>(Schema);
        builder.AddIntegrationTopic("reference", partitions: 3, topic => topic
            .Event<RateImported>(e => e.CurrencyCode)
            .Event<RateIndexValueSet>(e => e.IndexCode));
        builder.Services.Configure<NbrbOptions>(builder.Configuration.GetSection(NbrbOptions.Section));
        builder.Services.AddScoped<ExchangeRateService>();
        builder.Services.AddHttpClient<NbrbRateImporter>((sp, http) =>
            http.BaseAddress = sp.GetRequiredService<IOptions<NbrbOptions>>().Value.BaseAddress);
        builder.Services.AddSingleton<NbrbImportJob>();
        var nbrb = builder.Configuration.GetSection(NbrbOptions.Section).Get<NbrbOptions>() ?? new NbrbOptions();
        if (nbrb.Enabled)
        {
            builder.AddRecurringJob<ImportNbrbRates>("reference-nbrb-rates", nbrb.Cron);
        }

        builder.Services.AddScoped<IModuleSeeder, SystemDictionariesSeeder>();
        builder.Services.AddScoped<IModuleSeeder, CalendarSeeder>();
        builder.Services.AddScoped<IModuleSeeder, RateIndexSeeder>();
        builder.Services.AddValidatorsFromAssemblyContaining<CreateEntryRequestValidator>(includeInternalTypes: true);
        return builder;
    }

    public static IEndpointRouteBuilder MapReferenceEndpoints(this IEndpointRouteBuilder app)
    {
        DictionaryEndpoints.Map(app);
        ExchangeRateEndpoints.Map(app);
        CalendarEndpoints.Map(app);
        RateIndexEndpoints.Map(app);
        return app;
    }
}
