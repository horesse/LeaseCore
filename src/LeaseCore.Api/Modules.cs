using System.Reflection;
using LeaseCore.Billing;
using LeaseCore.Catalog;
using LeaseCore.Contracts;
using LeaseCore.Origination;
using LeaseCore.Parties;
using LeaseCore.Products;
using LeaseCore.Reference;
using LeaseCore.Search;

namespace LeaseCore.Api;

/// <summary>Composition root of the modular monolith: the only place that knows every module.</summary>
public static class Modules
{
    public static readonly Assembly[] Assemblies =
    [
        typeof(PartiesModule).Assembly,
        typeof(ReferenceModule).Assembly,
        typeof(CatalogModule).Assembly,
        typeof(ProductsModule).Assembly,
        typeof(OriginationModule).Assembly,
        typeof(ContractsModule).Assembly,
        typeof(BillingModule).Assembly,
        typeof(SearchModule).Assembly,
    ];

    public static IHostApplicationBuilder AddModules(this IHostApplicationBuilder builder) => builder
        .AddPartiesModule()
        .AddReferenceModule()
        .AddCatalogModule()
        .AddProductsModule()
        .AddOriginationModule()
        .AddContractsModule()
        .AddBillingModule()
        .AddSearchModule();
}
