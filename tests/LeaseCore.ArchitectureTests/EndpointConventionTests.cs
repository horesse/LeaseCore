using System.Reflection;
using LeaseCore.Api.Endpoints;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Wolverine.Attributes;
using Wolverine.Http;
using Wolverine.Marten;

namespace LeaseCore.ArchitectureTests;

/// <summary>
/// HTTP endpoints are Wolverine endpoints (docs/endpoints.md). Wolverine finds an endpoint by the verb attribute on a
/// public method of a public, top-level type and silently skips anything else, so an endpoint under other rules would
/// not fail anything: it would just be gone.
/// </summary>
public sealed class EndpointConventionTests
{
    private static readonly Assembly[] WithEndpoints = [.. Solution.Modules, Solution.Infrastructure, typeof(AccountEndpoints).Assembly];

    private static IEnumerable<Type> EndpointTypes => WithEndpoints
        .SelectMany(a => a.GetTypes())
        .Where(t => t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Any(m => m.GetCustomAttribute<WolverineHttpMethodAttribute>() is not null));

    [Fact]
    public void Endpoints_are_public_methods_of_public_classes_named_Endpoints()
    {
        var types = EndpointTypes.ToList();
        Assert.True(types.Count > 20, $"Only {types.Count} endpoint classes found.");

        var violations = types
            .Where(t => !t.IsPublic || t.IsGenericType || !t.Name.EndsWith("Endpoints", StringComparison.Ordinal))
            .Select(t => t.FullName)
            .Concat(types.SelectMany(t => t.GetMethods(BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                .Where(m => m.GetCustomAttribute<WolverineHttpMethodAttribute>() is not null)
                .Select(m => $"{m.DeclaringType!.FullName}.{m.Name}"))
            .ToList();

        Assert.True(violations.Count == 0, "Not discovered by Wolverine: " + string.Join(", ", violations));
    }

    /// <summary>A public method of an endpoint class without a verb attribute is an endpoint that lost its route.</summary>
    [Fact]
    public void Every_public_method_of_an_endpoint_class_has_a_route()
    {
        var violations = WithEndpoints
            .SelectMany(a => a.GetTypes())
            .Where(t => t.Name.EndsWith("Endpoints", StringComparison.Ordinal))
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(m => !m.IsSpecialName && m.GetCustomAttribute<WolverineHttpMethodAttribute>() is null)
            .Select(m => $"{m.DeclaringType!.FullName}.{m.Name}")
            .ToList();

        Assert.True(violations.Count == 0, "Public methods without a route: " + string.Join(", ", violations));
    }

    /// <summary>
    /// A read opens no transaction (docs/endpoints.md): a GET either takes a Marten query session, or is marked
    /// <c>[NonTransactional]</c> when it reads a DbContext. AutoApplyTransactions would otherwise wrap every read of a
    /// DbContext or a document session in a transaction it does not need.
    /// </summary>
    [Fact]
    public void Reads_open_no_transaction()
    {
        var violations = EndpointTypes
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(m => m.GetCustomAttribute<WolverineGetAttribute>() is not null)
            .Where(m => m.GetCustomAttribute<NonTransactionalAttribute>() is null && m.DeclaringType!.GetCustomAttribute<NonTransactionalAttribute>() is null)
            .Where(m => m.GetParameters().Any(p => OpensTransaction(p.ParameterType)))
            .Select(m => $"{m.DeclaringType!.FullName}.{m.Name}")
            .ToList();

        Assert.True(violations.Count == 0, "Mark [NonTransactional] or read through IQuerySession: " + string.Join(", ", violations));
    }

    /// <summary>
    /// A write leaves its transaction to Wolverine: it changes the DbContext or appends events and returns the messages it
    /// cascades, and the data and the outbox commit together (docs/endpoints.md). <c>[NonTransactional]</c> on a class
    /// would silently take that away from every write added to it later, so it goes on reads only.
    /// </summary>
    [Fact]
    public void Writes_are_transactional()
    {
        var violations = EndpointTypes
            .Where(t => t.GetCustomAttribute<NonTransactionalAttribute>() is not null)
            .Select(t => t.FullName)
            .Concat(EndpointTypes
                .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
                .Where(m => m.GetCustomAttribute<WolverineHttpMethodAttribute>() is not (null or WolverineGetAttribute))
                .Where(m => m.GetCustomAttribute<NonTransactionalAttribute>() is not null)
                .Select(m => $"{m.DeclaringType!.Name}.{m.Name}")
                .Where(name => !OwnTheirTransaction.Contains(name)))
            .ToList();

        Assert.True(violations.Count == 0, "Writes outside Wolverine's transaction: " + string.Join(", ", violations));
    }

    /// <summary>
    /// Writes that must know whether the commit went through before they answer: each creates an account in Keycloak
    /// and deletes it again when the save fails.
    /// </summary>
    private static readonly HashSet<string> OwnTheirTransaction = ["EmployeeEndpoints.Hire", "EmployeeEndpoints.BindAccount", "AccountAdminEndpoints.Create"];

    /// <summary>
    /// Messages leave with the transaction as cascading messages (a returned event or <c>OutgoingMessages</c>), not
    /// through <c>IDbContextOutbox</c>: one way to publish, and the handler stays a function of its input.
    /// </summary>
    [Fact]
    public void Nothing_publishes_through_the_DbContext_outbox()
    {
        var violations = WithEndpoints
            .SelectMany(a => a.GetTypes())
            .SelectMany(t => t.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance).Cast<MethodBase>()
                .Concat(t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                .Where(m => m.GetParameters().Any(p => IsDbContextOutbox(p.ParameterType)))
                .Select(m => $"{t.FullName}.{m.Name}"))
            .ToList();

        Assert.True(violations.Count == 0, "Return cascading messages instead of IDbContextOutbox: " + string.Join(", ", violations));
    }

    private static bool IsDbContextOutbox(Type type) =>
        type.FullName?.StartsWith("Wolverine.EntityFrameworkCore.IDbContextOutbox", StringComparison.Ordinal) == true;

    private static bool OpensTransaction(Type type) =>
        typeof(Microsoft.EntityFrameworkCore.DbContext).IsAssignableFrom(type)
        || type == typeof(Marten.IDocumentSession)
        || (type.IsGenericType && type.GetGenericTypeDefinition().FullName == "Wolverine.EntityFrameworkCore.IDbContextOutbox`1");

    /// <summary>Routes are not mapped with Minimal API any more: a <c>MapGet</c> next to Wolverine would bypass its rules.</summary>
    [Fact]
    public void Nothing_maps_minimal_api_routes()
    {
        var violations = WithEndpoints.SelectMany(a => FindMinimalApiRoutes(a.Location)).ToList();

        Assert.True(violations.Count == 0, "Minimal API routes: " + string.Join(", ", violations));
    }

    [Fact]
    public void Detector_flags_minimal_api_routes()
    {
        var violations = FindMinimalApiRoutes(typeof(EndpointConventionTests).Assembly.Location);

        Assert.Contains(violations, v => v.Contains(nameof(MinimalApiRoute), StringComparison.Ordinal));
    }

    private static List<string> FindMinimalApiRoutes(string assemblyPath)
    {
        using var module = ModuleDefinition.ReadModule(assemblyPath);

        return module.GetTypes()
            .SelectMany(type => type.Methods.Where(m => m.HasBody).Select(method => (type, method)))
            .Where(x => x.method.Body.Instructions.Any(i =>
                i.OpCode.FlowControl == FlowControl.Call
                && i.Operand is MethodReference
                {
                    DeclaringType.FullName: "Microsoft.AspNetCore.Builder.EndpointRouteBuilderExtensions",
                    Name: "MapGet" or "MapPost" or "MapPut" or "MapDelete" or "MapPatch" or "MapMethods" or "MapGroup" or "Map",
                }))
            .Select(x => $"{x.type.FullName}::{x.method.Name}")
            .ToList();
    }

    private static class MinimalApiRoute
    {
        public static void Map(Microsoft.AspNetCore.Routing.IEndpointRouteBuilder app) =>
            Microsoft.AspNetCore.Builder.EndpointRouteBuilderExtensions.MapGet(app, "/x", () => "x");
    }
}
