using LeaseCore.Infrastructure.Auditing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace LeaseCore.Api.IntegrationTests;

public sealed class PrivacyRetentionTests(ApiFixture api)
{
    [Fact]
    public async Task Audit_retention_can_delete_only_eligible_entries_via_its_dedicated_operation()
    {
        await using var scope = api.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AuditDbContext>();
        var ct = TestContext.Current.CancellationToken;
        var correlation = $"privacy-retention-{Guid.NewGuid():N}";
        var eligible = new DateTimeOffset(1995, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var cutoff = eligible.AddYears(1);
        var retained = cutoff.AddYears(1);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            insert into audit.entries(occurred_at, user_id, correlation_id, entity, action, changes)
            values ({eligible}, 'system', {correlation}, 'test', 'Added', '[]'),
                   ({retained}, 'system', {correlation}, 'test', 'Added', '[]')
            """, ct);

        await Assert.ThrowsAsync<PostgresException>(() =>
            db.Database.ExecuteSqlInterpolatedAsync($"delete from audit.entries where correlation_id = {correlation}", ct));
        var removed = await db.Database.SqlQuery<int>($"""select audit.delete_expired_entries({cutoff}, 500) as "Value" """).SingleAsync(ct);
        Assert.True(removed >= 1);
        Assert.Equal(retained, (await db.Entries.AsNoTracking().SingleAsync(e => e.CorrelationId == correlation, ct)).OccurredAt);
    }
}
