using LeaseCore.Search.Endpoints;
using LeaseCore.Search.Index;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace LeaseCore.Search;

/// <summary>Проекции в Elasticsearch, реестры (SRC-*, ORG-6).</summary>
public static class SearchModule
{
    public static IHostApplicationBuilder AddSearchModule(this IHostApplicationBuilder builder)
    {
        ElasticsearchClient.Register(builder);
        builder.Services.AddScoped<ContractIndex>();
        builder.Services.AddHostedService<ContractIndexRebuild>();
        return builder;
    }

    public static IEndpointRouteBuilder MapSearchEndpoints(this IEndpointRouteBuilder app)
    {
        SearchEndpoints.Map(app);
        return app;
    }
}
