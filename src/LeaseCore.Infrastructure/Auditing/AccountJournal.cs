using System.Text.Json;
using LeaseCore.Infrastructure.Web;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace LeaseCore.Infrastructure.Auditing;

/// <summary>
/// CMN-3 for what is not a record of a module (design A2, A10): a sign-in and an action of the administrator on a Keycloak
/// account (a block, a reset of the password, an end of sessions). Each is one entry of the journal about the account,
/// written at once, by who did it and from where.
/// </summary>
public sealed class AccountJournal(AuditDbContext db, IHttpContextAccessor httpContextAccessor, TimeProvider clock)
{
    /// <summary>The entity of a sign-in.</summary>
    public const string SignIn = "auth.SignIn";

    /// <summary>The entity of an action on an account.</summary>
    public const string AccountAction = "auth.Account";

    /// <summary>The field of an action that names the account's login, for the journal of the company (design A10).</summary>
    public const string LoginField = "Login";

    /// <summary>Writes <paramref name="changes"/> about <paramref name="account"/> as one entry of <paramref name="entity"/>.</summary>
    public async Task RecordAsync(string entity, string account, IReadOnlyList<AuditChange> changes, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var http = httpContextAccessor.HttpContext;
        var user = http?.User;
        var row = new
        {
            occurred_at = clock.GetUtcNow(),
            user_id = user?.FindFirst("sub")?.Value ?? AuditInterceptor.SystemUser,
            user_name = user?.FindFirst("name")?.Value ?? user?.FindFirst("preferred_username")?.Value,
            correlation_id = Correlation.Current(http),
            ip_address = http?.Connection.RemoteIpAddress?.ToString(),
            account,
            entity,
            action = AuditAction.Recorded.ToString(),
            changes,
        };

        const string sql = """
            insert into audit.entries (occurred_at, user_id, user_name, correlation_id, ip_address, account, entity, action, changes)
            select occurred_at, user_id, user_name, correlation_id, ip_address, account, entity, action, changes
            from jsonb_to_recordset(@rows) as r(
                occurred_at timestamptz, user_id text, user_name text, correlation_id text, ip_address text, account text, entity text,
                action text, changes jsonb)
            """;
        var rows = new NpgsqlParameter("rows", NpgsqlDbType.Jsonb) { Value = JsonSerializer.Serialize(new[] { row }, AuditJson.Options) };
        await db.Database.ExecuteSqlRawAsync(sql, [rows], ct);
    }

    /// <summary>When each of <paramref name="accounts"/> signed in last.</summary>
    public async Task<IReadOnlyDictionary<string, DateTimeOffset>> LastSignInsAsync(IReadOnlyCollection<string> accounts, CancellationToken ct) =>
        await db.Entries.AsNoTracking()
            .Where(e => e.Entity == SignIn && e.Account != null && accounts.Contains(e.Account))
            .GroupBy(e => e.Account!)
            .Select(g => new { Account = g.Key, At = g.Max(e => e.OccurredAt) })
            .ToDictionaryAsync(x => x.Account, x => x.At, ct);
}
