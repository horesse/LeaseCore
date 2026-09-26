using System.Reflection;
using LeaseCore.Api;
using LeaseCore.Documents;
using LeaseCore.Formulas;
using LeaseCore.Infrastructure.Persistence;
using LeaseCore.SharedKernel.Money;

namespace LeaseCore.ArchitectureTests;

internal static class Solution
{
    public const string Prefix = "LeaseCore.";

    public static readonly Assembly SharedKernel = typeof(Money).Assembly;
    public static readonly Assembly Infrastructure = typeof(ModuleDbContextRegistration).Assembly;

    /// <summary>Shared formula engine (section 4.12), used by Products and later by Catalog and Origination.</summary>
    public static readonly Assembly Formulas = typeof(FormulaEngine).Assembly;

    /// <summary>Shared docx template engine (DOC-2, DOC-3), used by Products to check and by Contracts to print.</summary>
    public static readonly Assembly Documents = typeof(DocxTemplate).Assembly;

    /// <summary>Module implementation assemblies, e.g. LeaseCore.Parties.</summary>
    public static readonly Assembly[] Modules = LeaseCore.Api.Modules.Assemblies;

    /// <summary>Public contract assemblies, e.g. LeaseCore.Parties.Contracts.</summary>
    public static readonly Assembly[] Contracts = Modules.Select(m => Assembly.Load(ContractsNameOf(m))).ToArray();

    public static string ContractsNameOf(Assembly module) => module.GetName().Name + ".Contracts";

    public static string Name(this Assembly assembly) => assembly.GetName().Name!;
}
