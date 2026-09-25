using Microsoft.Extensions.Hosting;

namespace LeaseCore.Search;

/// <summary>Проекции в Elasticsearch, реестры (SRC-*, ORG-6).</summary>
public static class SearchModule
{
    public static IHostApplicationBuilder AddSearchModule(this IHostApplicationBuilder builder)
    {
        return builder;
    }
}
