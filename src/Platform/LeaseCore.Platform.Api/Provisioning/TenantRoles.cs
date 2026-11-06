using System.Security.Cryptography;
using LeaseCore.Infrastructure.Secrets;
using LeaseCore.Platform.Api.Backups;
using LeaseCore.Platform.Api.Clusters;
using LeaseCore.Platform.Api.Domain;
using LeaseCore.Platform.Api.Persistence;
using LeaseCore.Platform.Contracts;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Wolverine;

namespace LeaseCore.Platform.Api.Provisioning;

/// <summary>
/// The company's own PostgreSQL role (docs/multitenancy.md, «Роль на компанию»): <c>lc_&lt;код&gt;</c> owns the company's
/// database and every object in it, logs in to it only (<c>CONNECT</c> is taken from <c>PUBLIC</c>), and its password lives
/// in OpenBao, where LeaseCore reads it. The platform keeps the role on every cluster that has a database of the company:
/// the new one, the target of a move, the copy of a restore. Without OpenBao (<c>ConnectionStrings:openbao</c>) there are
/// no roles and LeaseCore logs in with the cluster's credentials, as before them.
/// </summary>
public sealed class TenantRoles(IConfiguration configuration, ClusterDatabases clusters)
{
    private const string Alphabet = "abcdefghijkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    /// <summary>The platform has OpenBao: companies get roles of their own.</summary>
    public bool IsConfigured => TenantSecrets.Client(configuration) is not null;

    /// <summary>
    /// The company's role on <paramref name="cluster"/> with its password from OpenBao (a new one is made and stored the
    /// first time), the owner of <paramref name="database"/> and of what is in it. Repeats do no harm.
    /// </summary>
    public async Task<string> EnsureAsync(string tenantId, string cluster, string database, CancellationToken ct)
    {
        var store = TenantSecrets.Client(configuration)
            ?? throw new InvalidOperationException("Roles of the companies need OpenBao: set ConnectionStrings:openbao.");
        var role = TenantSecrets.RoleOf(tenantId);
        var path = TenantSecrets.DatabasePath(tenantId);
        var secret = await store.ReadAsync(path, ct);
        if (secret is null || !secret.TryGetValue("password", out var password))
        {
            password = RandomNumberGenerator.GetString(Alphabet, 40);
            await store.WriteAsync(path, new Dictionary<string, string>(StringComparer.Ordinal) { ["role"] = role, ["password"] = password }, ct);
        }

        await using (var server = new NpgsqlConnection(clusters.ConnectionString(cluster)))
        {
            await server.OpenAsync(ct);
            // A role that is there keeps its password: setting the same one again gives it a new SCRAM salt, and PgBouncer,
            // which keeps the secret it read, would refuse the company's connections.
            if (await ScalarAsync(server, "select 1 from pg_roles where rolname = @role", ct, ("role", role)) is null)
            {
                await ExecuteFormattedAsync(server, "select format('create role %I with login password %L', @role, @password)", ct, ("role", role), ("password", password));
            }

            await ExecuteFormattedAsync(server, "select format('alter database %I owner to %I', @database, @role)", ct, ("database", database), ("role", role));
            await ExecuteFormattedAsync(server, "select format('revoke connect, temporary on database %I from public', @database)", ct, ("database", database));
        }

        await using var company = new NpgsqlConnection(clusters.ConnectionString(cluster, database));
        await company.OpenAsync(ct);
        await using var reassign = new NpgsqlCommand(ReassignSql(role), company);
        await reassign.ExecuteNonQueryAsync(ct);
        return role;
    }

    /// <summary>Forgets the company's password in OpenBao: its databases are gone everywhere.</summary>
    public async Task ForgetAsync(string tenantId, CancellationToken ct)
    {
        if (TenantSecrets.Client(configuration) is { } store)
        {
            await store.DeleteAsync(TenantSecrets.DatabasePath(tenantId), ct);
        }
    }

    /// <summary>
    /// Hands every schema, table, view, sequence, routine and type of the company's database to its role. An object of an
    /// extension stays its own, a sequence of a column goes with its table. Not <c>REASSIGN OWNED</c>: that would take the
    /// cluster's other databases too.
    /// </summary>
    private static string ReassignSql(string role) =>
        $$"""
        do $reassign$
        declare
            owner constant text := '{{role}}';
            item record;
        begin
            for item in
                select n.nspname from pg_namespace n
                where n.nspname not like 'pg\_%' and n.nspname <> 'information_schema' and pg_get_userbyid(n.nspowner) <> owner
                  and not exists (select 1 from pg_depend d where d.classid = 'pg_namespace'::regclass and d.objid = n.oid and d.deptype = 'e')
            loop
                execute format('alter schema %I owner to %I', item.nspname, owner);
            end loop;

            for item in
                select n.nspname, c.relname, c.relkind from pg_class c join pg_namespace n on n.oid = c.relnamespace
                where n.nspname not like 'pg\_%' and n.nspname <> 'information_schema' and c.relkind in ('r', 'p', 'v', 'm', 'f', 'S')
                  and pg_get_userbyid(c.relowner) <> owner
                  and not exists (select 1 from pg_depend d where d.classid = 'pg_class'::regclass and d.objid = c.oid
                                  and (d.deptype = 'e' or (c.relkind = 'S' and d.deptype in ('a', 'i'))))
            loop
                execute format(
                    case item.relkind
                        when 'S' then 'alter sequence %I.%I owner to %I'
                        when 'v' then 'alter view %I.%I owner to %I'
                        when 'm' then 'alter materialized view %I.%I owner to %I'
                        when 'f' then 'alter foreign table %I.%I owner to %I'
                        else 'alter table %I.%I owner to %I'
                    end, item.nspname, item.relname, owner);
            end loop;

            for item in
                select p.oid::regprocedure as routine from pg_proc p join pg_namespace n on n.oid = p.pronamespace
                where n.nspname not like 'pg\_%' and n.nspname <> 'information_schema' and pg_get_userbyid(p.proowner) <> owner
                  and not exists (select 1 from pg_depend d where d.classid = 'pg_proc'::regclass and d.objid = p.oid and d.deptype = 'e')
            loop
                execute format('alter routine %s owner to %I', item.routine, owner);
            end loop;

            for item in
                select t.oid::regtype as type, t.typtype from pg_type t join pg_namespace n on n.oid = t.typnamespace
                where n.nspname not like 'pg\_%' and n.nspname <> 'information_schema' and pg_get_userbyid(t.typowner) <> owner
                  and (t.typtype in ('d', 'e', 'r') or (t.typtype = 'c' and (select c.relkind from pg_class c where c.oid = t.typrelid) = 'c'))
                  and not exists (select 1 from pg_depend d where d.classid = 'pg_type'::regclass and d.objid = t.oid and d.deptype = 'e')
            loop
                execute format(case item.typtype when 'd' then 'alter domain %s owner to %I' else 'alter type %s owner to %I' end, item.type, owner);
            end loop;
        end
        $reassign$;
        """;

    private static async Task<object?> ScalarAsync(NpgsqlConnection connection, string sql, CancellationToken ct, params (string Name, object Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return await command.ExecuteScalarAsync(ct);
    }

    /// <summary>Runs the statement PostgreSQL's <c>format</c> builds: names and the password quoted by the server.</summary>
    private static async Task ExecuteFormattedAsync(NpgsqlConnection connection, string sql, CancellationToken ct, params (string Name, object Value)[] parameters)
    {
        var statement = (string)(await ScalarAsync(connection, sql, ct, parameters))!;
        await using var command = new NpgsqlCommand(statement, connection);
        await command.ExecuteNonQueryAsync(ct);
    }
}

/// <summary>Gives a role of its own to every company from before the roles (<see cref="AssignTenantRolesHandler"/>).</summary>
public sealed record AssignTenantRoles;

/// <summary>
/// The companies prepared before the roles, or while OpenBao was not there, get theirs: the role takes their database
/// over and LeaseCore reconnects as it on <see cref="TenantChanged"/>. A company in a move or a restore waits for the next
/// run; one whose cluster does not answer too.
/// </summary>
public static partial class AssignTenantRolesHandler
{
    public static async Task<OutgoingMessages> Handle(
        AssignTenantRoles message, PlatformDbContext db, TenantRoles roles, ILogger<TenantRoles> logger, TimeProvider clock, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (!roles.IsConfigured)
        {
            return [];
        }

        var moving = await db.Moves.Where(m => m.Step != MoveStep.Done && m.Step != MoveStep.Cancelled).Select(m => m.TenantId)
            .Union(db.Restores.Where(r => r.Step != RestoreStep.Done && r.Step != RestoreStep.Cancelled).Select(r => r.TenantId))
            .ToListAsync(ct);
        var waiting = await db.Tenants
            .Where(t => t.Role == null && t.Status != TenantStatus.Provisioning && t.Status != TenantStatus.Deleted && !moving.Contains(t.Id))
            .ToListAsync(ct);
        var changed = new OutgoingMessages();
        foreach (var tenant in waiting)
        {
            try
            {
                tenant.UseRole(await roles.EnsureAsync(tenant.Id, tenant.Cluster, tenant.Database, ct));
            }
            catch (Exception e) when (e is NpgsqlException or InvalidOperationException or HttpRequestException)
            {
                RoleNotAssigned(logger, e, tenant.Id);
                continue;
            }

            db.Journal.Add(JournalEntry.Write(clock.GetUtcNow(), "platform", tenant.Id, "tenant.role", $"База {tenant.Database} передана роли {tenant.Role}"));
            changed.Add(new TenantChanged(tenant.ToRecord()));
        }

        return changed;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Tenant {Tenant} got no role of its own; the next run tries again")]
    private static partial void RoleNotAssigned(ILogger logger, Exception exception, string tenant);
}
