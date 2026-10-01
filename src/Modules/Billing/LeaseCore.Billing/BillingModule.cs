using FluentValidation;
using LeaseCore.Billing.Contracts;
using LeaseCore.Billing.Endpoints;
using LeaseCore.Billing.Ledger;
using LeaseCore.Billing.Payments;
using LeaseCore.Billing.Persistence;
using LeaseCore.Infrastructure.Jobs;
using LeaseCore.Infrastructure.Messaging;
using LeaseCore.Infrastructure.Pdf;
using LeaseCore.Infrastructure.Persistence;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace LeaseCore.Billing;

/// <summary>Начисления, платежи, разнесение, пени, сальдо (PAY-*).</summary>
public static class BillingModule
{
    /// <summary>PostgreSQL schema owned by this module.</summary>
    public const string Schema = "billing";

    public static IHostApplicationBuilder AddBillingModule(this IHostApplicationBuilder builder)
    {
        builder.AddModuleDbContext<BillingDbContext>(Schema);
        builder.AddIntegrationTopic("billing", partitions: 6, topic => topic
            .Event<AccountChanged>(e => e.ContractId)
            .Event<PaymentReceived>(e => e.ContractId)
            .Event<AccountWentOverdue>(e => e.ContractId));
        builder.Services.AddScoped<ContractLedger>();
        builder.Services.AddScoped<PaymentIntake>();
        builder.AddPdfConverter();
        builder.Services.AddSingleton<LedgerJob>();
        var ledger = builder.Configuration.GetSection(LedgerJobOptions.Section).Get<LedgerJobOptions>() ?? new LedgerJobOptions();
        if (ledger.Enabled)
        {
            builder.AddRecurringJob<RunLedgerJob>("billing-ledger", ledger.Cron);
        }

        builder.Services.AddValidatorsFromAssemblyContaining<ManualPaymentValidator>(includeInternalTypes: true);
        return builder;
    }

    public static IEndpointRouteBuilder MapBillingEndpoints(this IEndpointRouteBuilder app)
    {
        BillingEndpoints.Map(app);
        ReconciliationEndpoints.Map(app);
        return app;
    }
}
