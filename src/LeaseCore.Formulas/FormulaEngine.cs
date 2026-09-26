using System.Globalization;
using NCalc;
using NCalc.Handlers;

namespace LeaseCore.Formulas;

/// <summary>Outcome of one evaluation: a value of the formula's type or the error text shown to the user.</summary>
public sealed record FormulaResult(object? Value, string? Error)
{
    public bool Succeeded => Error is null;

    /// <summary>FRM-9: the variables and table rows the formula read, with their values, in the order of the formula.</summary>
    public IReadOnlyList<FormulaInput> Inputs { get; init; } = [];

    internal static FormulaResult Fail(string error, IReadOnlyList<FormulaInput>? inputs = null) => new(null, error) { Inputs = inputs ?? [] };

    /// <summary>Value equality, the inputs compared item by item: the same data gives an equal result (FRM-7).</summary>
    public bool Equals(FormulaResult? other) =>
        other is not null && Equals(Value, other.Value) && Error == other.Error && Inputs.SequenceEqual(other.Inputs);

    public override int GetHashCode() => HashCode.Combine(Value, Error, Inputs.Count);
}

/// <summary>FRM-9: one input of an evaluation, e.g. <c>item.chr.age = 3</c> or <c>lookup('coef', 'tractor') = 1.2</c>.</summary>
public sealed record FormulaInput(string Name, object? Value);

/// <summary>FRM-10: a table of coefficients from reference data, read by <c>lookup('code', key)</c>.</summary>
/// <param name="Rows">Coefficient by row key (the dictionary entry code) valid on the formula's date.</param>
public sealed record LookupTable(string Code, string Name, IReadOnlyDictionary<string, decimal> Rows);

/// <summary>FRM-4: problems found when a formula is saved. An empty list means the formula can be published.</summary>
public sealed record FormulaCheck(IReadOnlyList<string> Errors)
{
    public bool IsValid => Errors.Count == 0;
}

/// <summary>
/// Formula engine over NCalc (section 4.12). Formulas are expressions only, see nothing but the variables passed
/// in and the closed list of functions (FRM-3), and compute in <see cref="decimal"/> without reading the system
/// clock, so the same inputs always give the same result (FRM-7). Values: numbers are <see cref="decimal"/>,
/// dates are <see cref="DateOnly"/>, a missing value is <c>null</c>.
/// </summary>
public static class FormulaEngine
{
    /// <summary>FRM-3: the closed list of functions. A new function is added only in code.</summary>
    public static readonly IReadOnlyList<string> Functions = ["if", "in", "min", "max", "abs", "round", "year", "monthsBetween", "coalesce", "lookup"];

    private static readonly HashSet<string> AllowedFunctions = new(Functions, StringComparer.OrdinalIgnoreCase);

    private const ExpressionOptions Options =
        ExpressionOptions.DecimalAsDefault
        | ExpressionOptions.AllowNullParameter
        | ExpressionOptions.IgnoreCaseAtBuiltInFunctions
        | ExpressionOptions.RoundAwayFromZero
        | ExpressionOptions.OrdinalStringComparer
        | ExpressionOptions.NoCache;

    // Two generated contexts for the trial run: formulas often branch on a flag or a threshold, so the second
    // context flips booleans and moves numbers and dates to reach the other branch.
    private static readonly Dictionary<FormulaType, object>[] Samples =
    [
        new() { [FormulaType.Decimal] = 1m, [FormulaType.Boolean] = true, [FormulaType.String] = "a", [FormulaType.Date] = new DateOnly(2026, 1, 1) },
        new() { [FormulaType.Decimal] = 12.5m, [FormulaType.Boolean] = false, [FormulaType.String] = "", [FormulaType.Date] = new DateOnly(2020, 6, 15) },
    ];

    /// <summary>
    /// FRM-4: the formula parses, uses only known functions and catalog variables, and its trial run on generated
    /// values gives <paramref name="expected"/>.
    /// </summary>
    public static FormulaCheck Check(string? expression, FormulaType expected, VariableCatalog catalog)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            return new FormulaCheck(["Формула не заполнена."]);
        }

        var parsed = Parse(expression);
        if (parsed.Error is { } syntax)
        {
            return new FormulaCheck([syntax]);
        }

        var errors = new List<string>();
        foreach (var function in parsed.Expression!.GetFunctionNames().Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!AllowedFunctions.Contains(function))
            {
                errors.Add($"Функция «{function}» недоступна. Доступны: {string.Join(", ", Functions)}.");
            }
        }

        var parameters = parsed.Expression.GetParameterNames().Distinct(StringComparer.Ordinal).ToList();
        foreach (var name in parameters)
        {
            if (!catalog.TryGet(name, out _))
            {
                errors.Add($"Неизвестная переменная [{name}].");
            }
        }

        var calls = LookupCalls(parsed.Expression.GetLogicalExpression()!);
        foreach (var call in calls)
        {
            if (call.Table is null)
            {
                errors.Add("lookup() принимает код таблицы строкой в кавычках и ключ: lookup('код_таблицы', ключ).");
            }
            else if (!catalog.Tables.ContainsKey(call.Table))
            {
                errors.Add(catalog.Tables.Count == 0
                    ? $"Таблицы «{call.Table}» нет в НСИ."
                    : $"Таблицы «{call.Table}» нет в НСИ. Доступны: {string.Join(", ", catalog.Tables.Keys.Order(StringComparer.Ordinal))}.");
            }
        }

        if (errors.Count > 0)
        {
            return new FormulaCheck(errors);
        }

        // Trial run: the formula is wrong if a run gives another type, or if every run fails.
        var failures = new List<string>();
        foreach (var sample in Samples)
        {
            var values = parameters.ToDictionary(n => n, n => (object?)sample[Variable(catalog, n).Type], StringComparer.Ordinal);
            var result = Evaluate(expression, values, expected, catalog.Tables, lenient: true);
            if (result.Succeeded)
            {
                continue;
            }

            if (result.Error!.StartsWith(TypeMismatch, StringComparison.Ordinal))
            {
                return new FormulaCheck([result.Error]);
            }

            failures.Add(result.Error);
        }

        return failures.Count == Samples.Length ? new FormulaCheck([failures[0]]) : new FormulaCheck([]);
    }

    /// <summary>Evaluates the formula and checks that the result has the <paramref name="expected"/> type.</summary>
    /// <param name="tables">FRM-10: the tables <c>lookup()</c> may read, by code.</param>
    public static FormulaResult Evaluate(
        string expression, IReadOnlyDictionary<string, object?> values, FormulaType expected, IReadOnlyDictionary<string, LookupTable>? tables = null) =>
        Evaluate(expression, values, expected, tables, lenient: false);

    /// <summary>Evaluates the formula. Variables missing from <paramref name="values"/> are <c>null</c>.</summary>
    /// <param name="tables">FRM-10: the tables <c>lookup()</c> may read, by code.</param>
    public static FormulaResult Evaluate(
        string expression, IReadOnlyDictionary<string, object?> values, IReadOnlyDictionary<string, LookupTable>? tables = null) =>
        Evaluate(expression, values, tables, lenient: false);

    /// <summary>FRM-10: codes of the tables the formula reads with <c>lookup('code', key)</c>.</summary>
    public static IReadOnlyList<string> LookupTables(string? expression)
    {
        if (string.IsNullOrWhiteSpace(expression) || Parse(expression) is not { Expression: { } formula })
        {
            return [];
        }

        return LookupCalls(formula.GetLogicalExpression()!).Select(c => c.Table).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
    }

    private static FormulaResult Evaluate(
        string expression, IReadOnlyDictionary<string, object?> values, FormulaType expected, IReadOnlyDictionary<string, LookupTable>? tables, bool lenient)
    {
        var result = Evaluate(expression, values, tables, lenient);
        if (!result.Succeeded)
        {
            return result;
        }

        if (result.Value is null)
        {
            return FormulaResult.Fail("Формула не дала значения: не хватает данных для её переменных.", result.Inputs);
        }

        var actual = TypeOf(result.Value);
        return actual == expected
            ? result
            : FormulaResult.Fail($"{TypeMismatch} ожидается {Describe(expected)}, получено {Describe(actual)}.", result.Inputs);
    }

    private static FormulaResult Evaluate(
        string expression, IReadOnlyDictionary<string, object?> values, IReadOnlyDictionary<string, LookupTable>? tables, bool lenient)
    {
        var parsed = Parse(expression);
        if (parsed.Error is { } syntax)
        {
            return FormulaResult.Fail(syntax);
        }

        var formula = parsed.Expression!;
        foreach (var function in formula.GetFunctionNames())
        {
            if (!AllowedFunctions.Contains(function))
            {
                return FormulaResult.Fail($"Функция «{function}» недоступна.");
            }
        }

        var missing = new List<string>();
        var inputs = new List<FormulaInput>();
        foreach (var name in formula.GetParameterNames().Distinct(StringComparer.Ordinal))
        {
            formula.Parameters[name] = values.TryGetValue(name, out var value) ? ToEngine(value) : null;
            inputs.Add(new FormulaInput(name, values.GetValueOrDefault(name)));
            if (formula.Parameters[name] is null)
            {
                missing.Add(name);
            }
        }

        // NCalc treats a comparison with null as false, so a rule over an empty characteristic would silently
        // pass. A formula that reads an empty variable fails instead, unless it handles the gap with coalesce().
        var handlesGaps = formula.GetFunctionNames().Contains("coalesce", StringComparer.OrdinalIgnoreCase);
        if (missing.Count > 0 && !handlesGaps)
        {
            return FormulaResult.Fail(
                $"Нет значений переменных: {string.Join(", ", missing.Distinct().Select(m => $"[{m}]"))}. Заполните их или используйте coalesce().",
                inputs);
        }

        formula.Functions["year"] = Year;
        formula.Functions["monthsBetween"] = MonthsBetween;
        formula.Functions["coalesce"] = Coalesce;
        formula.Functions["lookup"] = args => Lookup(args, tables, lenient, inputs);

        try
        {
            return new FormulaResult(FromEngine(formula.Evaluate()), null) { Inputs = inputs };
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return FormulaResult.Fail($"Ошибка вычисления: {Explain(exception)}", inputs);
        }
    }

    public static FormulaType TypeOf(object value) => value switch
    {
        decimal => FormulaType.Decimal,
        bool => FormulaType.Boolean,
        string => FormulaType.String,
        DateOnly => FormulaType.Date,
        _ => throw new ArgumentException($"Unsupported formula value {value.GetType().Name}.", nameof(value)),
    };

    private const string TypeMismatch = "Тип результата не совпадает:";

    private static FormulaVariable Variable(VariableCatalog catalog, string name) =>
        catalog.TryGet(name, out var variable) ? variable : throw new InvalidOperationException($"Unknown variable {name}.");

    private static (Expression? Expression, string? Error) Parse(string expression)
    {
        var formula = new Expression(expression, Options) { CultureInfo = CultureInfo.InvariantCulture };
        if (formula.HasErrors() || formula.GetLogicalExpression() is null)
        {
            return (null, $"Формула не разбирается: {formula.Error?.Message}");
        }

        // NCalc reads integer literals as Int32 and divides two of them in double (10 / 3 = 3.3333333333333335).
        // Money math must stay in decimal, so every integer literal becomes a decimal before evaluation.
        var tree = formula.GetLogicalExpression()!;
        ToDecimalLiterals(tree);
        formula.LogicalExpression = tree;

        return (formula, null);
    }

    private static void ToDecimalLiterals(LogicalExpression node)
    {
        switch (node)
        {
            case ValueExpression { Type: NCalc.ValueType.Integer } value:
                value.Value = Convert.ToDecimal(value.Value, CultureInfo.InvariantCulture);
                value.Type = NCalc.ValueType.Float;
                break;
            case BinaryExpression binary:
                ToDecimalLiterals(binary.LeftExpression);
                ToDecimalLiterals(binary.RightExpression);
                break;
            case UnaryExpression unary:
                ToDecimalLiterals(unary.Expression);
                break;
            case TernaryExpression ternary:
                ToDecimalLiterals(ternary.LeftExpression);
                ToDecimalLiterals(ternary.MiddleExpression);
                ToDecimalLiterals(ternary.RightExpression);
                break;
            case Function function:
                ToDecimalLiterals(function.Parameters);
                break;
            case LogicalExpressionList list:
                for (var i = 0; i < list.Count; i++)
                {
                    ToDecimalLiterals(list[i]);
                }

                break;
        }
    }

    private static object? ToEngine(object? value) => value switch
    {
        null => null,
        DateOnly date => date.ToDateTime(TimeOnly.MinValue),
        int or long or short or byte or double or float => Convert.ToDecimal(value, CultureInfo.InvariantCulture),
        _ => value,
    };

    private static object? FromEngine(object? value) => value switch
    {
        null => null,
        DateTime moment => DateOnly.FromDateTime(moment),
        int or long or short or byte => Convert.ToDecimal(value, CultureInfo.InvariantCulture),
        double or float => throw new InvalidOperationException("вычисление ушло в двоичную арифметику."),
        decimal or bool or string => value,
        _ => throw new InvalidOperationException($"неподдерживаемый тип значения {value.GetType().Name}."),
    };

    private static object? Year(FunctionData args)
    {
        Arity(args, "year", 1);
        return args.Evaluate(0) switch
        {
            null => null,
            DateTime date => (decimal)date.Year,
            var other => throw new InvalidOperationException($"year() ожидает дату, получено «{other}»."),
        };
    }

    /// <summary>Whole months from the first date to the second, negative when the second date is earlier.</summary>
    private static object? MonthsBetween(FunctionData args)
    {
        Arity(args, "monthsBetween", 2);
        if (args.Evaluate(0) is not DateTime from || args.Evaluate(1) is not DateTime to)
        {
            return null;
        }

        var months = ((to.Year - from.Year) * 12) + to.Month - from.Month;
        if (months > 0 && to.Day < from.Day)
        {
            months--;
        }
        else if (months < 0 && to.Day > from.Day)
        {
            months++;
        }

        return (decimal)months;
    }

    /// <summary>
    /// FRM-10: the coefficient of the row <c>key</c> in the table. A missing key is an error, not a silent default:
    /// the formula handles it with <c>coalesce()</c> only if the key itself is empty. In a trial run (FRM-4) any key
    /// reads the table's first row, since generated values are not real keys.
    /// </summary>
    private static object? Lookup(FunctionData args, IReadOnlyDictionary<string, LookupTable>? tables, bool lenient, List<FormulaInput> inputs)
    {
        Arity(args, "lookup", 2);
        if (args.Evaluate(0) is not string code)
        {
            throw new InvalidOperationException("lookup() ожидает код таблицы строкой: lookup('код_таблицы', ключ).");
        }

        if (tables is null || !tables.TryGetValue(code, out var table))
        {
            throw new InvalidOperationException($"таблицы «{code}» нет в НСИ.");
        }

        var key = args.Evaluate(1) switch
        {
            null => null,
            string text => text,
            decimal number => number.ToString("0.############################", CultureInfo.InvariantCulture),
            bool flag => flag ? "true" : "false",
            DateTime date => DateOnly.FromDateTime(date).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            var other => Convert.ToString(other, CultureInfo.InvariantCulture),
        };
        if (key is null)
        {
            inputs.Add(new FormulaInput($"lookup('{code}', —)", null));
            return null;
        }

        decimal value;
        if (table.Rows.TryGetValue(key, out var found))
        {
            value = found;
        }
        else if (lenient)
        {
            value = table.Rows.Count > 0 ? table.Rows.First().Value : 1m;
        }
        else
        {
            throw new InvalidOperationException($"в таблице «{table.Name}» ({code}) нет строки «{key}» на дату заявления.");
        }

        inputs.Add(new FormulaInput($"lookup('{code}', '{key}')", value));
        return value;
    }

    private sealed record LookupCall(string? Table);

    /// <summary>The <c>lookup()</c> calls of the tree; <see cref="LookupCall.Table"/> is null when the code is not a string literal.</summary>
    private static List<LookupCall> LookupCalls(LogicalExpression root)
    {
        var calls = new List<LookupCall>();
        Walk(root, node =>
        {
            if (node is Function function && string.Equals(function.Identifier.Name, "lookup", StringComparison.OrdinalIgnoreCase))
            {
                calls.Add(new LookupCall(
                    function.Parameters.Count > 0 && function.Parameters[0] is ValueExpression { Type: NCalc.ValueType.String, Value: string table }
                        ? table
                        : null));
            }
        });
        return calls;
    }

    private static void Walk(LogicalExpression node, Action<LogicalExpression> visit)
    {
        visit(node);
        switch (node)
        {
            case BinaryExpression binary:
                Walk(binary.LeftExpression, visit);
                Walk(binary.RightExpression, visit);
                break;
            case UnaryExpression unary:
                Walk(unary.Expression, visit);
                break;
            case TernaryExpression ternary:
                Walk(ternary.LeftExpression, visit);
                Walk(ternary.MiddleExpression, visit);
                Walk(ternary.RightExpression, visit);
                break;
            case Function function:
                Walk(function.Parameters, visit);
                break;
            case LogicalExpressionList list:
                for (var i = 0; i < list.Count; i++)
                {
                    Walk(list[i], visit);
                }

                break;
        }
    }

    private static object? Coalesce(FunctionData args)
    {
        Arity(args, "coalesce", 2);
        return args.Evaluate(0) ?? args.Evaluate(1);
    }

    private static void Arity(FunctionData args, string name, int count)
    {
        if (args.Count != count)
        {
            throw new InvalidOperationException($"{name}() принимает аргументов: {count}.");
        }
    }

    private static string Explain(Exception exception) => exception switch
    {
        DivideByZeroException => "деление на ноль.",
        InvalidOperationException { Message: var message } => message,
        _ => exception.Message,
    };

    private static string Describe(FormulaType type) => type switch
    {
        FormulaType.Decimal => "число",
        FormulaType.Boolean => "да/нет",
        FormulaType.String => "строка",
        FormulaType.Date => "дата",
        _ => type.ToString(),
    };
}
