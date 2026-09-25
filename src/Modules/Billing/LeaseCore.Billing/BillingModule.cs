using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Billing.Persistence;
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
        return builder;
    }
}
