using LeaseCore.Infrastructure.Auditing;
using LeaseCore.Parties.Persistence;
using LeaseCore.SharedKernel.Scoping;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Wolverine.Attributes;

namespace LeaseCore.Parties.Privacy;

public sealed class PersonalDataRetentionOptions
{
    public const string Section = "Privacy:Retention";

    public int? PartyHistoryMonths { get; set; }

    public int? AuditMonths { get; set; }

    public int? ConsentEvidenceMonths { get; set; }

    public int? ClosedRequestsMonths { get; set; }

    public bool Apply { get; set; }

    public string? ApprovalReference { get; set; }
}

public sealed record RunPersonalDataRetention;

[SystemHandler("Retention applies to superseded versions and audit entries across all units.")]
public static partial class PersonalDataRetentionHandler
{
    private const int BatchSize = 500;

    [NonTransactional]
    public static async Task Handle(
        RunPersonalDataRetention _, PartiesDbContext parties, AuditDbContext audit,
        IOptions<PersonalDataRetentionOptions> settings, TimeProvider clock, ILogger<RunPersonalDataRetention> logger, CancellationToken ct)
    {
        var options = settings.Value;
        var now = clock.GetLocalNow();
        if (options.PartyHistoryMonths is { } historyMonths)
        {
            var cutoff = now.AddMonths(-historyMonths).UtcDateTime;
            var count = options.Apply
                ? await parties.Database.ExecuteSqlInterpolatedAsync($"""
                    delete from parties.parties_history where history_id in (
                        select history_id from parties.parties_history where sys_to < {cutoff}
                        order by sys_to, history_id limit {BatchSize} for update skip locked
                    )
                    """, ct)
                : await parties.Database.SqlQuery<int>($"""
                    select count(*)::int as "Value" from (
                        select 1 from parties.parties_history where sys_to < {cutoff} limit {BatchSize}
                    ) as eligible
                    """).SingleAsync(ct);
            RetentionBatch(logger, "party-history", count, options.Apply);
        }

        if (options.AuditMonths is { } auditMonths)
        {
            var cutoff = now.AddMonths(-auditMonths).ToUniversalTime();
            var ids = audit.Entries.Where(e => e.OccurredAt < cutoff)
                .OrderBy(e => e.OccurredAt).ThenBy(e => e.Id).Select(e => e.Id).Take(BatchSize);
            var count = options.Apply
                ? await audit.Database.SqlQuery<int>($"""select audit.delete_expired_entries({cutoff}, {BatchSize}) as "Value" """).SingleAsync(ct)
                : await ids.CountAsync(ct);
            RetentionBatch(logger, "audit", count, options.Apply);
        }

        if (options.ConsentEvidenceMonths is { } consentMonths)
        {
            var cutoff = DateOnly.FromDateTime(now.AddMonths(-consentMonths).DateTime);
            // Withdrawals have a different trigger: cessation of processing verified by the operator.
            var ids = parties.PrivacyConsents.Where(c => c.WithdrawnAt == null && c.ExpiresOn < cutoff)
                .OrderBy(c => c.ExpiresOn).ThenBy(c => c.Id).Select(c => c.Id).Take(BatchSize);
            var count = options.Apply
                ? await parties.PrivacyConsents.Where(c => ids.Contains(c.Id)).ExecuteDeleteAsync(ct)
                : await ids.CountAsync(ct);
            RetentionBatch(logger, "consent-evidence", count, options.Apply);
        }

        if (options.ClosedRequestsMonths is { } requestMonths)
        {
            var cutoff = now.AddMonths(-requestMonths).ToUniversalTime();
            var ids = parties.PrivacyRequests.Where(r => r.ClosedAt < cutoff)
                .OrderBy(r => r.ClosedAt).ThenBy(r => r.Id).Select(r => r.Id).Take(BatchSize);
            var count = options.Apply
                ? await parties.PrivacyRequests.Where(r => ids.Contains(r.Id)).ExecuteDeleteAsync(ct)
                : await ids.CountAsync(ct);
            RetentionBatch(logger, "closed-requests", count, options.Apply);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Personal data retention for {Category}: {Count} records (apply: {Apply})")]
    private static partial void RetentionBatch(ILogger logger, string category, int count, bool apply);
}
