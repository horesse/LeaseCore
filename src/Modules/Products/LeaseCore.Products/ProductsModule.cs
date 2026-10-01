using FluentValidation;
using LeaseCore.Infrastructure.Messaging;
using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Products.Contracts;
using LeaseCore.Products.Endpoints;
using LeaseCore.Products.Persistence;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace LeaseCore.Products;

/// <summary>Продукты, версии, правила и формулы, схема формы, шаблоны (PRD-*, FRM-*, DOC-1).</summary>
public static class ProductsModule
{
    /// <summary>PostgreSQL schema owned by this module.</summary>
    public const string Schema = "products";

    public static IHostApplicationBuilder AddProductsModule(this IHostApplicationBuilder builder)
    {
        builder.AddModuleDbContext<ProductsDbContext>(Schema);
        builder.AddIntegrationTopic("products", partitions: 1, topic => topic
            .Event<ProductVersionPublished>(e => e.ProductId));
        builder.Services.AddScoped<ProductReferencesLoader>();
        builder.Services.AddValidatorsFromAssemblyContaining<CreateProductRequestValidator>(includeInternalTypes: true);
        return builder;
    }

    public static IEndpointRouteBuilder MapProductsEndpoints(this IEndpointRouteBuilder app)
    {
        ProductEndpoints.Map(app);
        ProductVersionEndpoints.Map(app);
        ProductPaymentEndpoints.Map(app);
        DocumentTemplateEndpoints.Map(app);
        return app;
    }
}
