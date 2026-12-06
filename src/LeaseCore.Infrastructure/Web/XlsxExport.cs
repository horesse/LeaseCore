using System.Linq.Expressions;
using System.Reflection;
using LeaseCore.Documents;
using LeaseCore.Infrastructure.Security;
using LeaseCore.SharedKernel.Masking;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace LeaseCore.Infrastructure.Web;

/// <summary>
/// SRC-4: a register's rows as an xlsx file. Columns name the row's properties, so ORG-9 holds in the file as in the
/// JSON answer: a <see cref="SensitiveAttribute"/> property is masked for a caller without <c>pii.read</c>, and a column
/// that computes something from a sensitive property is refused when it is declared, since no mask would apply to it.
/// </summary>
public sealed class XlsxExport<T>
{
    /// <summary>At most this many rows go into a file; a register filtered down further fits whole.</summary>
    public const int MaxRows = 10_000;

    private readonly List<(XlsxColumn Column, Func<T, bool, object?> Value)> _columns = [];

    /// <summary>A column showing a property as it is.</summary>
    public XlsxExport<T> Column<TValue>(string header, Expression<Func<T, TValue>> property, XlsxFormat format = XlsxFormat.Text, double width = 16) =>
        Column(header, property, v => v, format, width);

    /// <summary>A column showing a property through <paramref name="show"/> (a status as its label).</summary>
    public XlsxExport<T> Column<TValue>(
        string header, Expression<Func<T, TValue>> property, Func<TValue, object?> show, XlsxFormat format = XlsxFormat.Text, double width = 16)
    {
        ArgumentNullException.ThrowIfNull(property);
        ArgumentNullException.ThrowIfNull(show);
        var get = property.Compile();
        var member = property.Body is MemberExpression { Member: PropertyInfo info } access && access.Expression == property.Parameters[0] ? info : null;
        var sensitive = member?.GetCustomAttribute<SensitiveAttribute>(inherit: true);
        if (member is null && SensitiveMember(property.Body) is { } hidden)
        {
            throw new InvalidOperationException($"{typeof(T).Name}.{hidden.Name} is sensitive: export it as a column of its own, where it is masked.");
        }

        var applies = Condition(sensitive?.When);
        _columns.Add((new XlsxColumn(header, format, width), (row, canRead) =>
        {
            var value = get(row);
            if (sensitive is null || canRead || value is null || !applies(row!))
            {
                return show(value);
            }

            // As in JSON: a string keeps its partial mask, anything else (a status, a date) is hidden whole.
            return value is string text ? Mask.Apply(text, sensitive.Mode) : Mask.Hidden;
        }
        ));
        return this;
    }

    /// <summary>The file, named «<paramref name="name"/> dd.MM.yyyy.xlsx».</summary>
    public IResult File(HttpContext http, string name, IEnumerable<T> rows, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(http);
        var canRead = SensitiveDataMasking.CanReadSensitive(http);
        var bytes = Render(rows, canRead, name);
        SecurityLog.ProtectedResponse(http, "export", (http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? typeof(T).Name);
        return TypedResults.File(bytes, XlsxTable.ContentType, $"{name} {today:dd.MM.yyyy}.xlsx");
    }

    /// <summary>The workbook itself; <paramref name="canReadSensitive"/> is whether the reader holds <c>pii.read</c>.</summary>
    public byte[] Render(IEnumerable<T> rows, bool canReadSensitive, string sheet)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return XlsxTable.Render(
            sheet,
            _columns.Select(c => c.Column).ToList(),
            rows.Take(MaxRows).Select(row => (IReadOnlyList<object?>)_columns.Select(c => c.Value(row, canReadSensitive)).ToList()));
    }

    private static Func<object, bool> Condition(string? when)
    {
        if (when is null)
        {
            return _ => true;
        }

        var flag = typeof(T).GetProperty(when, BindingFlags.Public | BindingFlags.Instance)
            ?? throw new InvalidOperationException($"{typeof(T).Name}.{when} is not a property.");
        return owner => flag.GetValue(owner) is true;
    }

    private static PropertyInfo? SensitiveMember(Expression body)
    {
        var finder = new SensitiveFinder();
        finder.Visit(body);
        return finder.Found;
    }

    private sealed class SensitiveFinder : ExpressionVisitor
    {
        public PropertyInfo? Found { get; private set; }

        protected override Expression VisitMember(MemberExpression node)
        {
            if (node.Member is PropertyInfo property && property.GetCustomAttribute<SensitiveAttribute>(inherit: true) is not null)
            {
                Found ??= property;
            }

            return base.VisitMember(node);
        }
    }
}
