using LeaseCore.SharedKernel.Scoping;
using Microsoft.EntityFrameworkCore;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace LeaseCore.ArchitectureTests;

/// <summary>
/// ORG-5: <c>IgnoreQueryFilters</c> bypasses unit visibility, so it may only be called
/// from types marked <see cref="SystemHandlerAttribute"/> (penalties, statement import).
/// </summary>
public sealed class QueryFilterBypassTests
{
    [Fact]
    public void IgnoreQueryFilters_is_called_only_from_system_handlers()
    {
        var violations = Solution.Modules.Append(Solution.Infrastructure)
            .SelectMany(a => FindViolations(a.Location))
            .ToList();

        Assert.True(violations.Count == 0, "IgnoreQueryFilters outside [SystemHandler]: " + string.Join(", ", violations));
    }

    [Fact]
    public void Detector_flags_unmarked_callers_including_lambdas()
    {
        var violations = FindViolations(typeof(QueryFilterBypassTests).Assembly.Location);

        Assert.Contains(violations, v => v.Contains(nameof(UnmarkedBypass), StringComparison.Ordinal));
        Assert.DoesNotContain(violations, v => v.Contains(nameof(MarkedBypass), StringComparison.Ordinal));
    }

    private static List<string> FindViolations(string assemblyPath)
    {
        using var module = ModuleDefinition.ReadModule(assemblyPath);

        return module.GetTypes()
            .SelectMany(type => type.Methods.Where(m => m.HasBody).Select(method => (type, method)))
            .Where(x => CallsIgnoreQueryFilters(x.method) && !IsSystemHandler(x.type))
            .Select(x => $"{x.type.FullName}::{x.method.Name}")
            .ToList();
    }

    private static bool CallsIgnoreQueryFilters(MethodDefinition method) => method.Body.Instructions.Any(i =>
        i.OpCode.FlowControl == FlowControl.Call
        && i.Operand is MethodReference { Name: nameof(EntityFrameworkQueryableExtensions.IgnoreQueryFilters) });

    /// <summary>Lambdas and async state machines compile to nested types, so walk up to the declaring type.</summary>
    private static bool IsSystemHandler(TypeDefinition? type)
    {
        for (; type is not null; type = type.DeclaringType)
        {
            if (type.CustomAttributes.Any(a => a.AttributeType.FullName == typeof(SystemHandlerAttribute).FullName))
            {
                return true;
            }
        }

        return false;
    }

    private sealed class UnmarkedBypass
    {
        public static Func<IQueryable<object>, IQueryable<object>> Query => q => q.IgnoreQueryFilters();
    }

    [SystemHandler("detector self-test")]
    private sealed class MarkedBypass
    {
        public static Func<IQueryable<object>, IQueryable<object>> Query => q => q.IgnoreQueryFilters();
    }
}
