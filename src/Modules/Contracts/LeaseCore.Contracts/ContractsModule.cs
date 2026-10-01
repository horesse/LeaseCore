using LeaseCore.Contracts.Conclusion;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Endpoints;
using LeaseCore.Contracts.Payments;
using LeaseCore.Contracts.Persistence;
using LeaseCore.Contracts.Printing;
using LeaseCore.Contracts.Revisions;
using LeaseCore.Infrastructure.Messaging;
using LeaseCore.Infrastructure.Pdf;
using LeaseCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace LeaseCore.Contracts;

/// <summary>Договоры, редакции, версии черновиков, графики, печать (CTR-*, SCH-*, DOC-*).</summary>
public static class ContractsModule
{
    /// <summary>PostgreSQL schema owned by this module.</summary>
    public const string Schema = "contracts";

    public static IHostApplicationBuilder AddContractsModule(this IHostApplicationBuilder builder)
    {
        builder.AddModuleDbContext<ContractsDbContext>(Schema);
        builder.AddIntegrationTopic("contracts", partitions: 6, topic => topic
            .Event<ContractConcluded>(e => e.ContractId)
            .Event<ContractChanged>(e => e.ContractId)
            .Event<RevisionSigned>(e => e.ContractId)
            .Event<ContractStatusChanged>(e => e.ContractId));
        builder.Services.AddScoped<ContractConclusion>();
        builder.Services.AddScoped<ContractChanges>();
        builder.Services.AddScoped<ContractPrinting>();
        builder.AddPdfConverter();
        builder.Services.AddScoped<RevisionDrafting>();
        builder.Services.AddScoped<ContractPaymentResolver>();
        return builder;
    }

    public static IEndpointRouteBuilder MapContractsEndpoints(this IEndpointRouteBuilder app)
    {
        ContractEndpoints.Map(app);
        ContractDocumentEndpoints.Map(app);
        RevisionEndpoints.Map(app);
        return app;
    }
}
