using System.Reflection;
using NetArchTest.Rules;

namespace LeaseCore.ArchitectureTests;

/// <summary>Modules talk only through *.Contracts (section "Архитектура и стек").</summary>
public sealed class ModuleBoundaryTests
{
    public static TheoryData<string> ModuleNames => [.. Solution.Modules.Select(m => m.Name())];

    [Theory]
    [MemberData(nameof(ModuleNames))]
    public void Module_references_only_contracts_of_other_modules(string moduleName)
    {
        var module = Solution.Modules.Single(m => m.Name() == moduleName);
        var allowed = Solution.Contracts.Select(c => c.Name())
            .Append(Solution.SharedKernel.Name())
            .Append(Solution.Infrastructure.Name())
            .Append(Solution.Formulas.Name())
            .Append(Solution.Documents.Name())
            .ToHashSet();

        var violations = LeaseCoreReferences(module).Where(r => !allowed.Contains(r)).ToList();

        Assert.True(violations.Count == 0, $"{moduleName} must not reference {string.Join(", ", violations)}.");
    }

    [Fact]
    public void Contracts_reference_only_shared_kernel_and_other_contracts()
    {
        var allowed = Solution.Contracts.Select(c => c.Name()).Append(Solution.SharedKernel.Name()).ToHashSet();

        var violations = Solution.Contracts
            .SelectMany(c => LeaseCoreReferences(c).Where(r => !allowed.Contains(r)).Select(r => $"{c.Name()} -> {r}"))
            .ToList();

        Assert.True(violations.Count == 0, string.Join(Environment.NewLine, violations));
    }

    [Fact]
    public void Contracts_do_not_depend_on_persistence_or_messaging_infrastructure()
    {
        var result = Types.InAssemblies(Solution.Contracts)
            .ShouldNot()
            .HaveDependencyOnAny("Microsoft.EntityFrameworkCore", "Npgsql", "Wolverine", "Microsoft.AspNetCore")
            .GetResult();

        Assert.True(result.IsSuccessful, Failures(result));
    }

    [Fact]
    public void Shared_kernel_is_free_of_infrastructure()
    {
        var result = Types.InAssembly(Solution.SharedKernel)
            .ShouldNot()
            .HaveDependencyOnAny("Microsoft.EntityFrameworkCore", "Npgsql", "Wolverine", "Microsoft.AspNetCore", "LeaseCore.Infrastructure")
            .GetResult();

        Assert.True(result.IsSuccessful, Failures(result));
    }

    [Fact]
    public void Formula_engine_is_a_pure_library()
    {
        Assert.Empty(LeaseCoreReferences(Solution.Formulas));

        var result = Types.InAssembly(Solution.Formulas)
            .ShouldNot()
            .HaveDependencyOnAny("Microsoft.EntityFrameworkCore", "Npgsql", "Wolverine", "Microsoft.AspNetCore", "System.IO", "System.Net")
            .GetResult();

        Assert.True(result.IsSuccessful, Failures(result));
    }

    [Fact]
    public void Document_engine_is_a_library_without_module_or_infrastructure_dependencies()
    {
        Assert.Empty(LeaseCoreReferences(Solution.Documents));

        var result = Types.InAssembly(Solution.Documents)
            .ShouldNot()
            .HaveDependencyOnAny("Microsoft.EntityFrameworkCore", "Npgsql", "Wolverine", "Microsoft.AspNetCore", "System.Net")
            .GetResult();

        Assert.True(result.IsSuccessful, Failures(result));
    }

    private static IEnumerable<string> LeaseCoreReferences(Assembly assembly) => assembly
        .GetReferencedAssemblies()
        .Select(r => r.Name!)
        .Where(n => n.StartsWith(Solution.Prefix, StringComparison.Ordinal));

    private static string Failures(NetArchTest.Rules.TestResult result) =>
        string.Join(Environment.NewLine, result.FailingTypeNames ?? []);
}
