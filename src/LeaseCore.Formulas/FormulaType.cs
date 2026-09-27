namespace LeaseCore.Formulas;

/// <summary>FRM-1: result type of a formula and type of a formula variable.</summary>
public enum FormulaType
{
    Decimal = 1,
    Boolean,
    String,
    Date,
}

/// <summary>FRM-2: a variable a formula may reference, e.g. <c>[item.chr.age]</c> (written without brackets here).</summary>
public sealed record FormulaVariable(string Name, FormulaType Type, string Description);

/// <summary>FRM-2: the variables available to formulas of one product version or asset schema.</summary>
public sealed class VariableCatalog
{
    private readonly Dictionary<string, FormulaVariable> _variables;

    /// <param name="tables">FRM-10: reference tables the formulas may read with <c>lookup()</c>.</param>
    public VariableCatalog(IEnumerable<FormulaVariable> variables, IEnumerable<LookupTable>? tables = null)
    {
        Tables = (tables ?? []).ToDictionary(t => t.Code, StringComparer.Ordinal);
        _variables = new Dictionary<string, FormulaVariable>(StringComparer.Ordinal);
        foreach (var variable in variables)
        {
            // The first declaration wins: a characteristic shared by several asset types has one type anyway.
            _variables.TryAdd(variable.Name, variable);
        }
    }

    public IReadOnlyCollection<FormulaVariable> Variables => _variables.Values;

    public IReadOnlyDictionary<string, LookupTable> Tables { get; }

    public bool TryGet(string name, out FormulaVariable variable) => _variables.TryGetValue(name, out variable!);
}
