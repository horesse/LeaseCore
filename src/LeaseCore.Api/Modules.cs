using System.Reflection;
using LeaseCore.Billing;
using LeaseCore.Catalog;
using LeaseCore.Contracts;
using LeaseCore.Deals;
using LeaseCore.Informing;
using LeaseCore.Infrastructure.Jobs;
using LeaseCore.Infrastructure.Messaging;
using LeaseCore.Infrastructure.Tenancy;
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
        typeof(DealsModule).Assembly,
        typeof(BillingModule).Assembly,
        typeof(SearchModule).Assembly,
        typeof(InformingModule).Assembly,
    ];

    /// <summary>The Kafka topics the modules declare, without starting anything: for the architecture test and the integration tests.</summary>
    public static IntegrationTopicRegistry DeclaredTopics()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.AddModules();
        builder.AddPlatformTopics();
        return builder.IntegrationTopics();
    }

    /// <summary>The background jobs the modules declare, without starting anything: for the architecture test.</summary>
    public static RecurringJobRegistry DeclaredJobs()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.AddModules();
        return builder.RecurringJobs();
    }

    public static IHostApplicationBuilder AddModules(this IHostApplicationBuilder builder) => builder
        .AddPartiesModule()
        .AddReferenceModule()
        .AddCatalogModule()
        .AddProductsModule()
        .AddOriginationModule()
        .AddContractsModule()
        .AddDealsModule()
        .AddBillingModule()
        .AddSearchModule()
        .AddInformingModule();
}
