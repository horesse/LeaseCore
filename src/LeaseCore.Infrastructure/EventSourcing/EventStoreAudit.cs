using System.Collections;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using LeaseCore.Infrastructure.Auditing;
using LeaseCore.Infrastructure.Web;
using LeaseCore.SharedKernel.Masking;
using Marten;
using Microsoft.AspNetCore.Http;

namespace LeaseCore.Infrastructure.EventSourcing;

/// <summary>
/// An event-sourced aggregate whose events go to the audit journal (CMN-3): its stream key, so the journal names the
/// aggregate, and its owner unit, so the journal hides its entries from other branches (ORG-4).
/// </summary>
public interface IAuditedStream : IVisibleDocument
{
    string StreamKey { get; }
}

/// <summary>
/// CMN-3 for event streams: every appended event becomes an entry of <c>audit.entries</c> in the transaction that appends
/// it, as <see cref="AuditInterceptor"/> does for a DbContext. The entry is the event itself (action
/// <see cref="AuditAction.Recorded"/>): its name from <see cref="DescriptionAttribute"/> and its scalar fields; nested
/// documents are marked changed, not copied. A field marked <see cref="SensitiveAttribute"/> is masked for a reader
/// without <c>pii.read</c>, as anywhere in the journal.
/// </summary>
internal sealed class EventStoreAudit(IHttpContextAccessor httpContextAccessor, TimeProvider clock) : DocumentSessionListenerBase
{
    /// <summary>The first change of every entry: the event's name.</summary>
    public const string EventField = "Событие";

    private const int MaxValueLength = 500;

    private const string Sql = """
        insert into audit.entries
            (occurred_at, user_id, user_name, correlation_id, ip_address, entity, entity_id, action, root_entity, root_id, owner_unit_path, changes)
        select occurred_at, user_id, user_name, correlation_id, ip_address, entity, entity_id, action, root_entity, root_id, owner_unit_path::ltree, changes
        from jsonb_to_recordset(?::jsonb) as r(
            occurred_at timestamptz, user_id text, user_name text, correlation_id text, ip_address text, entity text, entity_id bigint, action text,
            root_entity text, root_id bigint, owner_unit_path text, changes jsonb)
        """;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    public override Task BeforeSaveChangesAsync(IDocumentSession session, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(session);
        var streams = session.PendingChanges.Streams().Where(s => s.AggregateType is not null && s.Events.Count > 0).ToList();
        if (streams.Count == 0)
        {
            return Task.CompletedTask;
        }

        var schema = session.DocumentStore.Options.DatabaseSchemaName;
        var snapshots = session.PendingChanges.AllChangedFor<IAuditedStream>().ToDictionary(d => d.StreamKey, StringComparer.Ordinal);
        var http = httpContextAccessor.HttpContext;
        var user = http?.User;
        var userId = user?.FindFirst("sub")?.Value ?? AuditInterceptor.SystemUser;
        var userName = user?.FindFirst("name")?.Value ?? user?.FindFirst("preferred_username")?.Value;
        var correlation = Correlation.Current(http);
        var ip = http?.Connection.RemoteIpAddress?.ToString();
        var now = clock.GetUtcNow();

        var rows = streams
            .SelectMany(stream =>
            {
                var root = $"{schema}.{stream.AggregateType!.Name}";
                var id = long.TryParse(stream.Key, NumberStyles.None, CultureInfo.InvariantCulture, out var key) ? key : (long?)null;
                var owner = stream.Key is not null && snapshots.TryGetValue(stream.Key, out var snapshot) ? snapshot.OwnerUnitPath : null;
                return stream.Events.Select(e => new
                {
                    occurred_at = now,
                    user_id = userId,
                    user_name = userName,
                    correlation_id = correlation,
                    ip_address = ip,
                    entity = root,
                    entity_id = id,
                    action = nameof(AuditAction.Recorded),
                    root_entity = root,
                    root_id = id,
                    owner_unit_path = owner,
                    changes = Changes(e.Data),
                });
            })
            .ToList();
        session.QueueSqlCommand(Sql, JsonSerializer.Serialize(rows, Json));
        return Task.CompletedTask;
    }

    /// <summary>The event's name, then its scalar fields; who and when are the entry's own columns.</summary>
    internal static List<AuditChange> Changes(object data)
    {
        var type = data.GetType();
        var changes = new List<AuditChange> { new(EventField, null, type.GetCustomAttribute<DescriptionAttribute>()?.Description ?? type.Name) };
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length > 0 || property.Name is "By" or "At")
            {
                continue;
            }

            var value = property.GetValue(data);
            var sensitive = property.GetCustomAttribute<SensitiveAttribute>();
            if (IsScalar(property.PropertyType) || value is long[])
            {
                changes.Add(new AuditChange(property.Name, null, Format(value), sensitive?.Mode));
            }
            else if (value is not null)
            {
                changes.Add(new AuditChange(property.Name, null, null, sensitive?.Mode, Opaque: true));
            }
        }

        return changes;
    }

    private static bool IsScalar(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        return type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal) || type == typeof(DateOnly)
            || type == typeof(DateTimeOffset) || type == typeof(DateTime) || type == typeof(Guid);
    }

    private static string? Format(object? value)
    {
        var text = value switch
        {
            null => null,
            string s => s,
            DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            DateTimeOffset t => t.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture),
            bool b => b ? "true" : "false",
            IEnumerable<long> ids => string.Join(", ", ids),
            IEnumerable => null,
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString(),
        };
        return text is { Length: > MaxValueLength } ? string.Concat(text.AsSpan(0, MaxValueLength), "…") : text;
    }
}
