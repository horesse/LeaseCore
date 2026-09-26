using System.Reflection;

namespace LeaseCore.ArchitectureTests;

/// <summary>Section 5 «Арифметика денег»: amounts, rates and coefficients are decimal; binary floating point never holds data.</summary>
public sealed class MoneyTests
{
    [Fact]
    public void No_stored_or_transferred_value_is_double_or_float()
    {
        const BindingFlags members = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var violations = Solution.Modules
            .Concat(Solution.Contracts)
            .Append(Solution.SharedKernel)
            .Append(Solution.Formulas)
            .SelectMany(a => a.GetTypes())
            .Where(t => !t.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), inherit: false))
            .SelectMany(t => t.GetProperties(members).Select(p => (Type: t, p.Name, Value: p.PropertyType))
                .Concat(t.GetFields(members).Where(f => !f.Name.Contains('<', StringComparison.Ordinal)).Select(f => (Type: t, f.Name, Value: f.FieldType))))
            .Where(m => IsBinaryFloatingPoint(m.Value))
            .Select(m => $"{m.Type.FullName}.{m.Name}")
            .ToList();

        Assert.True(violations.Count == 0, $"Money and rates are decimal (section 5): {string.Join(", ", violations)}");
    }

    private static bool IsBinaryFloatingPoint(Type type)
    {
        var underlying = Nullable.GetUnderlyingType(type) ?? type;
        var element = underlying.IsArray ? underlying.GetElementType()! : underlying.IsGenericType ? underlying.GetGenericArguments().FirstOrDefault() ?? underlying : underlying;
        return element == typeof(double) || element == typeof(float) || underlying == typeof(double) || underlying == typeof(float);
    }
}
