using LeaseCore.Infrastructure.Hosting;
using Microsoft.Extensions.Configuration;

namespace LeaseCore.UnitTests.Infrastructure;

public sealed class DeploymentProfileTests
{
    [Fact]
    public void Demo_defaults_require_an_explicit_profile()
    {
        var values = new Dictionary<string, string?> { ["Database:Demo"] = "true" };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();

        Assert.Throws<InvalidOperationException>(() => DeploymentProfile.Validate(configuration));

        configuration["Deployment:Profile"] = "Demo";
        DeploymentProfile.Validate(configuration);
        DeploymentProfile.ValidateConnections(configuration, HostRole.All);
    }

    [Fact]
    public void Production_uses_dedicated_postgres_and_validated_tls()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:leasecore"] = "Host=db.example;Database=leasecore;Username=leasecore_api;SSL Mode=VerifyFull",
            ["ConnectionStrings:openfga"] = "https://authorization.example",
            ["Auth:Authority"] = "https://identity.example/realms/leasecore",
            ["Kafka:Client:security.protocol"] = "sasl_ssl",
        }).Build();

        DeploymentProfile.ValidateConnections(configuration, HostRole.Api);
        Assert.Throws<InvalidOperationException>(() => DeploymentProfile.ValidateConnections(configuration, HostRole.All));

        configuration["Kafka:Client:enable.ssl.certificate.verification"] = "false";
        Assert.Throws<InvalidOperationException>(() => DeploymentProfile.ValidateConnections(configuration, HostRole.Api));
    }
}
