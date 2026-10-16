using JasperFx;
using Npgsql;
using Weasel.Core;
using Weasel.Postgresql;

namespace LeaseCore.Infrastructure.Tenancy;

/// <summary>Creates the schema objects of Marten or Wolverine (Weasel's description of them) in a database they do not manage yet.</summary>
internal static class SchemaObjects
{
    public static async Task ApplyAsync(string connectionString, IEnumerable<ISchemaObject> objects, CancellationToken ct)
    {
        var all = objects.ToArray();
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        var migration = await SchemaMigration.DetermineAsync(connection, ct, all);
        if (migration.Difference != SchemaPatchDifference.None)
        {
            await new PostgresqlMigrator().ApplyAllAsync(connection, migration, AutoCreate.CreateOrUpdate, ct: ct);
        }
    }
}
