using System.Reflection;
using LeaseCore.Api;
using LeaseCore.Api.Endpoints;
using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.SharedKernel.Tenancy;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Wolverine.Http;

namespace LeaseCore.ArchitectureTests;

/// <summary>
/// Multi-tenancy (docs/multitenancy.md): a module reaches a company's data only through <see cref="CurrentTenant"/>,
/// and a paid function is marked where its endpoints and jobs are declared, with a name the plans know.
/// </summary>
public sealed class TenancyRuleTests
{
    private static readonly Assembly[] WithEndpoints = [.. Solution.Modules, Solution.Infrastructure, typeof(AccountEndpoints).Assembly];

    [Fact]
    public void Paid_functions_are_named_from_Features()
    {
        var marked = WithEndpoints
            .SelectMany(a => a.GetTypes())
            .SelectMany(t => t.GetCustomAttributes<RequiresFeatureAttribute>().Select(f => (Where: t.FullName!, f.Feature))
                .Concat(t.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                    .SelectMany(m => m.GetCustomAttributes<RequiresFeatureAttribute>().Select(f => (Where: $"{t.FullName}.{m.Name}", f.Feature)))))
            .Concat(Modules.DeclaredJobs().Jobs.Where(j => j.Feature is not null).Select(j => (Where: j.Name, Feature: j.Feature!)))
            .ToList();

        Assert.NotEmpty(marked);
        var unknown = marked.Where(m => !Features.All.Contains(m.Feature)).Select(m => $"{m.Where}: {m.Feature}").ToList();
        Assert.True(unknown.Count == 0, "Not a function of Features: " + string.Join(", ", unknown));
    }

    /// <summary>Informing is paid as a whole: a new endpoint class of the module that forgot the mark would be free.</summary>
    [Fact]
    public void Every_endpoint_of_informing_belongs_to_the_paid_function()
    {
        var informing = Solution.Modules.Single(a => a.Name() == "LeaseCore.Informing");
        var free = informing.GetTypes()
            .Where(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static).Any(m => m.GetCustomAttribute<WolverineHttpMethodAttribute>() is not null))
            .Where(t => t.GetCustomAttribute<RequiresFeatureAttribute>()?.Feature != Features.Informing)
            .Select(t => t.FullName)
            .ToList();

        Assert.True(free.Count == 0, "Mark [RequiresFeature(Features.Informing)]: " + string.Join(", ", free));
        Assert.Contains(Modules.DeclaredJobs().Jobs, j => j.Message.Assembly == informing && j.Feature == Features.Informing);
    }

    /// <summary>
    /// A module never opens a company's database by its connection string: the module's DbContext and Marten session
    /// get it from <see cref="CurrentTenant"/>, and code that reads the string itself would skip the guard of a missing tenant.
    /// </summary>
    [Fact]
    public void Modules_do_not_read_the_tenants_connection_string()
    {
        var violations = Solution.Modules.SelectMany(a => ReadsConnectionString(a.Location)).ToList();

        Assert.True(violations.Count == 0, "Use the module's DbContext or Marten session: " + string.Join(", ", violations));
    }

    private static IEnumerable<string> ReadsConnectionString(string assemblyPath)
    {
        using var module = ModuleDefinition.ReadModule(assemblyPath);
        return module.GetTypes()
            .SelectMany(type => type.Methods.Where(m => m.HasBody).Select(method => (type, method)))
            .Where(x => x.method.Body.Instructions.Any(i =>
                i.OpCode.FlowControl == FlowControl.Call
                && i.Operand is MethodReference
                {
                    Name: "get_" + nameof(LeaseCoreTenant.ConnectionString) or nameof(TenantCatalog.ConnectionName),
                    DeclaringType.FullName: var declaring,
                }
                && (declaring == typeof(LeaseCoreTenant).FullName || declaring == typeof(TenantCatalog).FullName)))
            .Select(x => $"{x.type.FullName}::{x.method.Name}")
            .ToList();
    }
}
