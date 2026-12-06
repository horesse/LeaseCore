using Microsoft.Extensions.Configuration;

namespace LeaseCore.Infrastructure.Hosting;

public static class DeploymentProfile
{
    public static bool IsDemo(IConfiguration configuration) =>
        string.Equals(configuration["Deployment:Profile"], "Demo", StringComparison.OrdinalIgnoreCase);

    public static void Validate(IConfiguration configuration)
    {
        var profile = configuration["Deployment:Profile"] ?? "Production";
        if (IsDemo(configuration))
        {
            return;
        }

        if (!string.Equals(profile, "Production", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Deployment:Profile must be Production or Demo.");
        }

        if (configuration.GetValue("Database:Demo", false)
            || configuration["Auth:Admin:ClientSecret"] == "leasecore-api-admin-dev-secret")
        {
            throw new InvalidOperationException("Production requires a real Keycloak realm and production configuration.");
        }
    }
}
