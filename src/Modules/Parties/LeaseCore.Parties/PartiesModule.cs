using FluentValidation;
using LeaseCore.Infrastructure.Authorization;
using LeaseCore.Infrastructure.Jobs;
using LeaseCore.Infrastructure.Messaging;
using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.Parties.Access;
using LeaseCore.Parties.Accounts;
using LeaseCore.Parties.Contracts;
using LeaseCore.Parties.Egr;
using LeaseCore.Parties.Endpoints;
using LeaseCore.Parties.Files;
using LeaseCore.Parties.Handlers;
using LeaseCore.Parties.Persistence;
using LeaseCore.Parties.Seeding;
using LeaseCore.Parties.Usage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Wolverine;

namespace LeaseCore.Parties;

/// <summary>Оргструктура, лица, роли, контакты, счета, комплаенс-статус (ORG-*, PER-*).</summary>
public static class PartiesModule
{
    /// <summary>PostgreSQL schema owned by this module.</summary>
    public const string Schema = "parties";

    public static IHostApplicationBuilder AddPartiesModule(this IHostApplicationBuilder builder)
    {
        builder.AddModuleDbContext<PartiesDbContext>(Schema);
        builder.AddIntegrationTopic("parties", partitions: 6, topic => topic
            .Event<PartyChanged>(e => e.PartyId)
            .Event<PartyEmailAdded>(e => e.PartyId)
            .Event<ClientComplianceChanged>(e => e.PartyId));

        // ORG-11: a move of the tree is applied one at a time, in the order it was made, so its events share one key.
        builder.AddIntegrationTopic("org-units", partitions: 1, topic => topic
            .Event<UnitMoved>(_ => "org-tree")
            .Event<UnitMoveCompleted>(_ => "org-tree"));
        builder.Services.AddHybridCache();
        builder.Services.AddScoped<IUserUnitDirectory, UserUnitDirectory>();
        builder.Services.AddScoped<DuplicateCheck>();
        builder.Services.AddScoped<Managers>();
        builder.Services.AddHttpClient<IAccountDirectory, KeycloakAccounts>();
        builder.Services.AddScoped<IModuleSeeder, PartiesSeeder>();

        // Design P7: «Заполнить из ЕГР»; a slow register must not hold the form.
        builder.Services.Configure<EgrOptions>(builder.Configuration.GetSection(EgrOptions.Section));
        builder.Services.AddHttpClient<IEgrRegistry, HttpEgrRegistry>((sp, http) =>
        {
            http.BaseAddress = sp.GetRequiredService<IOptions<EgrOptions>>().Value.BaseUrl;
            http.Timeout = TimeSpan.FromSeconds(10);
        });

        // ORG-17, ORG-18: the org structure keeps its tuples in OpenFGA; the job repairs what a lost message left behind.
        builder.Services.AddSingleton<IAccessTupleSource, PartiesAccessSource>();
        builder.Services.AddWolverineExtension<PartiesAccessQueue>();
        builder.Services.AddWolverineExtension<PartyFilesQueue>();
        if (builder.Configuration.GetSection("Parties:AccessJob") is var job && job.GetValue("Enabled", true))
        {
            builder.AddRecurringJob<ReconcileAccess>("parties-access", job["Cron"] ?? "17 * * * *");
        }

        // What the company uses of its plan goes to the platform every hour (docs/platform.md, «Квоты»).
        builder.Services.AddUsageMeter<UsersMeter>();
        if (builder.Configuration.GetSection("Parties:UsageJob") is var usage && usage.GetValue("Enabled", true))
        {
            builder.AddRecurringJob<ReportUsage>("parties-usage", usage["Cron"] ?? "41 * * * *");
        }

        if (builder.Configuration.GetSection("Parties:PowersOfAttorneyJob") is var poaJob && poaJob.GetValue("Enabled", true))
        {
            builder.AddRecurringJob<RemindPowersOfAttorney>("parties-powers-of-attorney", poaJob["Cron"] ?? "0 8 * * *");
        }

        builder.Services.AddValidatorsFromAssemblyContaining<SavePartyRequestValidator>(includeInternalTypes: true);
        return builder;
    }
}
