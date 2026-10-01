using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;

namespace LeaseCore.Infrastructure.Security;

public static class AuthorizationSetup
{
    public static IServiceCollection AddLeaseCoreAuthorization(this IServiceCollection services)
    {
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(Policies.Authenticated, p => p.RequireAuthenticatedUser())
            .AddPolicy(Policies.Staff, p => p.RequireRole(Roles.Staff))
            .AddPolicy(Policies.Workspace, p => p.RequireRole([.. Roles.Staff, Roles.Partner]))
            .AddPolicy(Policies.Origination, p => p.RequireRole(Roles.DealManager, Roles.Partner))
            .AddPolicy(Policies.ReferenceAdmin, p => p.RequireRole(Roles.ReferenceAdmin))
            .AddPolicy(Policies.ProductOwner, p => p.RequireRole(Roles.ProductOwner))
            .AddPolicy(Policies.DealManager, p => p.RequireRole(Roles.DealManager))
            .AddPolicy(Policies.Compliance, p => p.RequireRole(Roles.ComplianceOfficer))
            .AddPolicy(Policies.Accountant, p => p.RequireRole(Roles.Accountant))
            .AddPolicy(Policies.PiiRead, p => p.RequireRole(Roles.PiiRead))
            .AddPolicy(Policies.Informing, p => p.RequireRole(Roles.ReferenceAdmin, Roles.ProductOwner));
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, SecurityLoggingResultHandler>();

        return services;
    }
}
