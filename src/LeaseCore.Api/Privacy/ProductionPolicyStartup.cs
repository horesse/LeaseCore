using LeaseCore.Parties.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Api.Privacy;

internal sealed class ProductionPolicyStartup(IServiceScopeFactory scopes, TimeProvider clock) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PartiesDbContext>();
        var published = await db.PrivacyPolicy.AsNoTracking().Select(p => p.Published).SingleAsync(cancellationToken);
        if (published is null || !published.IsOperationalOn(DateOnly.FromDateTime(clock.GetLocalNow().DateTime)))
        {
            throw new InvalidOperationException("An effective privacy policy is required for production. Import the approved policy with the migrator.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
