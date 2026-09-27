using FluentValidation;
using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Parties.Accounts;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Parties.Endpoints;
using LeaseCore.Parties.Persistence;
using LeaseCore.Parties.Seeding;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace LeaseCore.Parties;

/// <summary>Оргструктура, лица, роли, контакты, счета, комплаенс-статус (ORG-*, PER-*).</summary>
public static class PartiesModule
{
    /// <summary>PostgreSQL schema owned by this module.</summary>
    public const string Schema = "parties";

    public static IHostApplicationBuilder AddPartiesModule(this IHostApplicationBuilder builder)
    {
        builder.AddModuleDbContext<PartiesDbContext>(Schema);
        builder.Services.AddHybridCache();
        builder.Services.AddScoped<IUserUnitDirectory, UserUnitDirectory>();
        builder.Services.AddScoped<DuplicateCheck>();
        builder.Services.AddHttpClient<IAccountDirectory, KeycloakAccounts>();
        builder.Services.AddScoped<IModuleSeeder, PartiesSeeder>();
        builder.Services.AddValidatorsFromAssemblyContaining<SavePartyRequestValidator>(includeInternalTypes: true);
        return builder;
    }

    public static IEndpointRouteBuilder MapPartiesEndpoints(this IEndpointRouteBuilder app)
    {
        OrgUnitEndpoints.Map(app);
        EmployeeEndpoints.Map(app);
        PartyEndpoints.Map(app);
        ComplianceEndpoints.Map(app);
        return app;
    }
}
