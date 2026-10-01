using FluentValidation;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Catalog.Endpoints;
using LeaseCore.Catalog.Persistence;
using LeaseCore.Catalog.Validation;
using LeaseCore.Infrastructure.Messaging;
using LeaseCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace LeaseCore.Catalog;

/// <summary>Характеристики, виды имущества, версии схем (CHR-*).</summary>
public static class CatalogModule
{
    /// <summary>PostgreSQL schema owned by this module.</summary>
    public const string Schema = "catalog";

    public static IHostApplicationBuilder AddCatalogModule(this IHostApplicationBuilder builder)
    {
        builder.AddModuleDbContext<CatalogDbContext>(Schema);
        builder.AddIntegrationTopic("catalog", partitions: 1, topic => topic
            .Event<AssetSchemaPublished>(e => e.AssetTypeId));
        builder.Services.AddScoped<AssetValuesValidationService>();
        builder.Services.AddValidatorsFromAssemblyContaining<SaveCharacteristicRequestValidator>(includeInternalTypes: true);
        return builder;
    }

    public static IEndpointRouteBuilder MapCatalogEndpoints(this IEndpointRouteBuilder app)
    {
        CharacteristicEndpoints.Map(app);
        AssetTypeEndpoints.Map(app);
        return app;
    }
}
