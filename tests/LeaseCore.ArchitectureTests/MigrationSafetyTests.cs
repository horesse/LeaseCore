using System.Reflection;
using System.Text.RegularExpressions;
using LeaseCore.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace LeaseCore.ArchitectureTests;

/// <summary>
/// The migrator updates the companies' databases while the API of the previous version still serves them (docs/operations.md),
/// so a migration only expands the schema: new tables, new nullable columns or ones with a default, new indexes. What
/// removes or narrows the old shape is a contract step, marked <see cref="ContractMigrationAttribute"/> with the reason.
/// </summary>
public sealed partial class MigrationSafetyTests
{
    /// <summary>The migrations before the migrator (PR 6) ran in one process with the API that needed them.</summary>
    private const string Baseline = "20261016000000";

    [Fact]
    public void A_migration_only_expands_the_schema_unless_it_is_a_marked_contract_step()
    {
        var migrations = Solution.Modules.Append(Solution.Infrastructure)
            .SelectMany(a => a.GetTypes())
            .Where(t => t is { IsAbstract: false } && t.IsSubclassOf(typeof(Migration)))
            .Select(t => (Type: t, Id: t.GetCustomAttribute<MigrationAttribute>()?.Id))
            .ToList();
        Assert.NotEmpty(migrations);

        var violations = migrations
            .Where(m => string.CompareOrdinal(m.Id, Baseline) >= 0 && m.Type.GetCustomAttribute<ContractMigrationAttribute>() is null)
            .SelectMany(m => Narrowing(((Migration)Activator.CreateInstance(m.Type)!).UpOperations).Select(o => $"{m.Id} {m.Type.Name}: {o}"))
            .ToList();

        Assert.True(violations.Count == 0, $"Contract steps without [ContractMigration]: {string.Join("; ", violations)}");
    }

    [Fact]
    public void The_check_sees_a_dropped_column_a_rename_and_a_column_made_required()
    {
        var operations = new MigrationOperation[]
        {
            new AddColumnOperation { Table = "t", Name = "c", ClrType = typeof(string), IsNullable = true },
            new DropColumnOperation { Table = "t", Name = "old" },
            new RenameColumnOperation { Table = "t", Name = "a", NewName = "b" },
            new AlterColumnOperation { Table = "t", Name = "n", ClrType = typeof(string), IsNullable = false, OldColumn = new AddColumnOperation { ClrType = typeof(string), IsNullable = true } },
            new SqlOperation { Sql = "ALTER TABLE parties.parties DROP COLUMN name;" },
        };

        Assert.Equal(4, Narrowing(operations).Count());
    }

    private static IEnumerable<string> Narrowing(IEnumerable<MigrationOperation> operations)
    {
        foreach (var operation in operations)
        {
            var reason = operation switch
            {
                DropColumnOperation drop => $"drops {drop.Table}.{drop.Name}",
                DropTableOperation drop => $"drops {drop.Name}",
                DropSchemaOperation drop => $"drops schema {drop.Name}",
                RenameColumnOperation rename => $"renames {rename.Table}.{rename.Name}",
                RenameTableOperation rename => $"renames {rename.Name}",
                AlterColumnOperation alter when alter.ClrType != alter.OldColumn.ClrType => $"changes the type of {alter.Table}.{alter.Name}",
                AlterColumnOperation alter when !alter.IsNullable && alter.OldColumn.IsNullable => $"makes {alter.Table}.{alter.Name} required",
                AlterColumnOperation alter when alter.MaxLength < (alter.OldColumn.MaxLength ?? int.MaxValue) => $"shortens {alter.Table}.{alter.Name}",
                AddColumnOperation add when !add.IsNullable && add.DefaultValue is null && add.DefaultValueSql is null && add.ComputedColumnSql is null
                    => $"adds required {add.Table}.{add.Name} without a default",
                SqlOperation sql when DestructiveSql().IsMatch(sql.Sql) => "drops or renames in raw SQL",
                _ => null,
            };
            if (reason is not null)
            {
                yield return reason;
            }
        }
    }

    [GeneratedRegex(@"\b(drop|rename)\s+(column|table|schema)\b|\brename\s+to\b", RegexOptions.IgnoreCase)]
    private static partial Regex DestructiveSql();
}
