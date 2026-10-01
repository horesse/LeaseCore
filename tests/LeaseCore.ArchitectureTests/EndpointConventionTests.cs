using System.Reflection;
using LeaseCore.Api.Endpoints;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Wolverine.Attributes;
using Wolverine.Http;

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
    /// An endpoint saves through its DbContext or a service that opens its own transaction (the outbox, the locks), as it
    /// did in Minimal API. Wolverine's AutoApplyTransactions would wrap it in one more transaction, so it is turned off
    /// for the HTTP side.
    /// </summary>
    [Fact]
    public void Endpoint_classes_are_not_transactional()
    {
        var violations = EndpointTypes
            .Where(t => t.GetCustomAttribute<NonTransactionalAttribute>() is null)
            .Select(t => t.FullName)
            .ToList();

        Assert.True(violations.Count == 0, "Mark [NonTransactional]: " + string.Join(", ", violations));
    }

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
