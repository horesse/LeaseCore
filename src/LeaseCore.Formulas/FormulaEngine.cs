using System.Globalization;
using NCalc;
using NCalc.Handlers;

namespace LeaseCore.Formulas;

/// <summary>Outcome of one evaluation: a value of the formula's type or the error text shown to the user.</summary>
public sealed record FormulaResult(object? Value, string? Error)
{
    public bool Succeeded => Error is null;

    internal static FormulaResult Fail(string error) => new(null, error);
}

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
    public static readonly IReadOnlyList<string> Functions = ["if", "in", "min", "max", "abs", "round", "year", "monthsBetween", "coalesce"];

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

        if (errors.Count > 0)
        {
            return new FormulaCheck(errors);
        }

        // Trial run: the formula is wrong if a run gives another type, or if every run fails.
        var failures = new List<string>();
        foreach (var sample in Samples)
        {
            var values = parameters.ToDictionary(n => n, n => (object?)sample[Variable(catalog, n).Type], StringComparer.Ordinal);
            var result = Evaluate(expression, values, expected);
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
    public static FormulaResult Evaluate(string expression, IReadOnlyDictionary<string, object?> values, FormulaType expected)
    {
        var result = Evaluate(expression, values);
        if (!result.Succeeded)
        {
            return result;
        }

        if (result.Value is null)
        {
            return FormulaResult.Fail("Формула не дала значения: не хватает данных для её переменных.");
        }

        var actual = TypeOf(result.Value);
        return actual == expected
            ? result
            : FormulaResult.Fail($"{TypeMismatch} ожидается {Describe(expected)}, получено {Describe(actual)}.");
    }

    /// <summary>Evaluates the formula. Variables missing from <paramref name="values"/> are <c>null</c>.</summary>
    public static FormulaResult Evaluate(string expression, IReadOnlyDictionary<string, object?> values)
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
        foreach (var name in formula.GetParameterNames())
        {
            formula.Parameters[name] = values.TryGetValue(name, out var value) ? ToEngine(value) : null;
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
                $"Нет значений переменных: {string.Join(", ", missing.Distinct().Select(m => $"[{m}]"))}. Заполните их или используйте coalesce().");
        }

        formula.Functions["year"] = Year;
        formula.Functions["monthsBetween"] = MonthsBetween;
        formula.Functions["coalesce"] = Coalesce;

        try
        {
            return new FormulaResult(FromEngine(formula.Evaluate()), null);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            return FormulaResult.Fail($"Ошибка вычисления: {Explain(exception)}");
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
