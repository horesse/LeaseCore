using System.Text.Json;
using FluentValidation;
using LeaseCore.Infrastructure.Hosting;
using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Endpoints.Access;
using LeaseCore.Parties.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LeaseCore.Parties.Seeding;

/// <summary>Installs the operator's approved first policy before the production API and worker start.</summary>
internal sealed class PrivacyPolicySeeder : IModuleSeeder
{
    public int Order => 20;

    public async Task SeedAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var configuration = services.GetRequiredService<IConfiguration>();
        if (DeploymentProfile.IsDemo(configuration) || configuration["Privacy:BootstrapPolicyFile"] is not { Length: > 0 } path)
        {
            return;
        }

        var db = services.GetRequiredService<PartiesDbContext>();
        var settings = await db.PrivacyPolicy.SingleAsync(cancellationToken);
        if (settings.Published is { IsDemo: false })
        {
            return;
        }

        await using var file = File.OpenRead(path);
        var content = await JsonSerializer.DeserializeAsync<PrivacyPolicyContent>(file, new JsonSerializerOptions(JsonSerializerDefaults.Web), cancellationToken)
            ?? throw new InvalidOperationException("The approved privacy policy document is empty.");
        await services.GetRequiredService<IValidator<SavePrivacyPolicyDraft>>()
            .ValidateAndThrowAsync(new SavePrivacyPolicyDraft(settings.Revision, content), cancellationToken);

        var clock = services.GetRequiredService<TimeProvider>();
        settings.SaveDraft(settings.Revision, content);
        settings.Publish(settings.Revision, clock.GetUtcNow(), DateOnly.FromDateTime(clock.GetLocalNow().DateTime));
        await db.SaveChangesAsync(cancellationToken);
    }
}
