using Microsoft.Extensions.Configuration;
using Npgsql;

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

    public static void ValidateConnections(IConfiguration configuration, HostRole role)
    {
        if (IsDemo(configuration))
        {
            return;
        }

        if (role == HostRole.All)
        {
            throw new InvalidOperationException("Set Host:Role to api, worker or migrator in production.");
        }

        var db = new NpgsqlConnectionStringBuilder(configuration.GetConnectionString("leasecore"));
        if (db.SslMode != SslMode.VerifyFull || string.IsNullOrWhiteSpace(db.Username)
            || string.Equals(db.Username, "postgres", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Production PostgreSQL requires a dedicated login and SSL Mode=VerifyFull.");
        }

        RequireHttps(configuration["Auth:Authority"], "Auth:Authority");
        if (configuration["Web:Authority"] is { } publicAuthority)
        {
            RequireHttps(publicAuthority, "Web:Authority");
        }

        if (!configuration.GetValue("Auth:RequireHttpsMetadata", true))
        {
            throw new InvalidOperationException("Production Keycloak metadata requires certificate validation over HTTPS.");
        }

        RequireHttps(configuration.GetConnectionString("openfga"), "ConnectionStrings:openfga");
        if (configuration.GetConnectionString("elasticsearch") is { Length: > 0 } search)
        {
            RequireHttps(search, "ConnectionStrings:elasticsearch");
        }

        var kafka = configuration.GetSection("Kafka:Client");
        if (kafka["security.protocol"] is not ("ssl" or "sasl_ssl")
            || string.Equals(kafka["enable.ssl.certificate.verification"], "false", StringComparison.OrdinalIgnoreCase)
            || string.Equals(kafka["ssl.endpoint.identification.algorithm"], "none", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Production Kafka requires TLS with certificate and hostname validation.");
        }
    }

    private static void RequireHttps(string? value, string key)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException($"Production requires an HTTPS URL for {key}.");
        }
    }
}
