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
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Wolverine;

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
        var ledger = builder.Configuration.GetSection(LedgerJobOptions.Section).Get<LedgerJobOptions>() ?? new LedgerJobOptions();
        if (ledger.Enabled)
        {
            builder.AddRecurringJob<RunLedgerJob>("billing-ledger", ledger.Cron);
        }

        builder.Services.AddValidatorsFromAssemblyContaining<ManualPaymentValidator>(includeInternalTypes: true);
        builder.Services.AddWolverineExtension<BillingQueue>();
        return builder;
    }

    /// <summary>Billing's durable local queue: the accounts of the ledger job (<see cref="ReconcileAccount"/>), one transaction each.</summary>
    public const string Queue = "billing";
}

internal sealed class BillingQueue : IWolverineExtension
{
    public void Configure(WolverineOptions options)
    {
        options.PublishMessage<ReconcileAccount>().ToLocalQueue(BillingModule.Queue);
        options.LocalQueue(BillingModule.Queue).UseDurableInbox();
    }
}
