using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace LeaseCore.Infrastructure.Security;

public static class AuthenticationSetup
{
    /// <summary>Audience added to access tokens by the Keycloak realm (deploy/keycloak).</summary>
    public const string Audience = "leasecore-api";

    /// <summary>JWT bearer against Keycloak (CMN-1). Authority comes from <c>Auth:Authority</c>.</summary>
    public static IHostApplicationBuilder AddLeaseCoreAuthentication(this IHostApplicationBuilder builder)
    {
        var authority = builder.Configuration["Auth:Authority"]
            ?? throw new InvalidOperationException("Auth:Authority is not configured.");

        builder.Services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.Authority = authority;
                options.Audience = Audience;
                options.RequireHttpsMetadata = builder.Configuration.GetValue(
                    "Auth:RequireHttpsMetadata", !builder.Environment.IsDevelopment());
                options.MapInboundClaims = false;
                options.TokenValidationParameters.NameClaimType = "preferred_username";
                options.TokenValidationParameters.RoleClaimType = "roles";
            });

        builder.Services.AddLeaseCoreAuthorization();
        return builder;
    }
}
