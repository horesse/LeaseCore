using LeaseCore.Infrastructure.Files;
using LeaseCore.Infrastructure.Messaging;
using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Origination.Checking;
using LeaseCore.Origination.Contracts;
using LeaseCore.Origination.Endpoints;
using LeaseCore.Origination.Persistence;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace LeaseCore.Origination;

/// <summary>Заявления (APP-*), файлы заявлений (CMN-2).</summary>
public static class OriginationModule
{
    /// <summary>PostgreSQL schema owned by this module.</summary>
    public const string Schema = "origination";

    public static IHostApplicationBuilder AddOriginationModule(this IHostApplicationBuilder builder)
    {
        builder.AddModuleDbContext<OriginationDbContext>(Schema);
        builder.AddIntegrationTopic("origination", partitions: 3, topic => topic
            .Event<ApplicationApproved>(e => e.ApplicationId));
        builder.AddFileStorage();
        builder.Services.AddScoped<ApplicationReview>();
        return builder;
    }

    public static IEndpointRouteBuilder MapOriginationEndpoints(this IEndpointRouteBuilder app)
    {
        ApplicationEndpoints.Map(app);
        return app;
    }
}
