using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace LeaseCore.Infrastructure.Persistence;

public static class JsonbConversion
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Stores a small value list as one scalar jsonb column. Unlike EF's <c>ToJson()</c> mapping it stays a
    /// plain column, so Hindsight versions it together with the rest of the row.
    /// </summary>
    public static PropertyBuilder<List<T>> HasJsonbConversion<T>(this PropertyBuilder<List<T>> property) => property
        .HasColumnType("jsonb")
        .HasConversion(
            v => JsonSerializer.Serialize(v, Options),
            v => JsonSerializer.Deserialize<List<T>>(v, Options) ?? new List<T>(),
            new ValueComparer<List<T>>(
                (a, b) => JsonSerializer.Serialize(a, Options) == JsonSerializer.Serialize(b, Options),
                v => JsonSerializer.Serialize(v, Options).GetHashCode(StringComparison.Ordinal),
                v => JsonSerializer.Deserialize<List<T>>(JsonSerializer.Serialize(v, Options), Options)!));
}

public static class LTreeConversion
{
    /// <summary>
    /// Maps an <see cref="LTree"/> through an explicit string converter. Needed on temporal entities:
    /// the EF snapshot records ltree history columns as <c>string</c>, and Hindsight 1.3 compares that
    /// with the live CLR type, so without an explicit converter it reports a store type change on every build.
    /// </summary>
    public static PropertyBuilder<LTree> HasLTreeConversion(this PropertyBuilder<LTree> property) => property
        .HasColumnType("ltree")
        .HasConversion(v => v.ToString(), v => new LTree(v));
}
