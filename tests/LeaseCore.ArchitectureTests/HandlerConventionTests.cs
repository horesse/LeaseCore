using System.Reflection;
using Wolverine.Attributes;

namespace LeaseCore.ArchitectureTests;

/// <summary>
/// Wolverine discovers message handlers only in types named <c>*Handler</c> or <c>*Consumer</c>. A type with a
/// <c>Handle</c> method under another name is silently skipped, and the mediator call fails at run time. A saga
/// (<see cref="Wolverine.Saga"/>) is the exception: Wolverine finds it by its base type, and its name is the business's.
/// </summary>
public sealed class HandlerConventionTests
{
    [Fact]
    public void Types_with_Handle_methods_follow_the_naming_convention()
    {
        var violations = Solution.Modules
            .SelectMany(m => m.GetTypes())
            .Where(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Any(m => m.Name is "Handle" or "HandleAsync"))
            .Where(t => !t.Name.EndsWith("Handler", StringComparison.Ordinal) && !t.Name.EndsWith("Consumer", StringComparison.Ordinal))
            .Where(t => !typeof(Wolverine.Saga).IsAssignableFrom(t))
            .Select(t => t.FullName)
            .ToList();

        Assert.True(violations.Count == 0, "Rename to *Handler: " + string.Join(", ", violations));
    }

    /// <summary>
    /// A query (a message another module asks with <c>InvokeAsync&lt;T&gt;</c>) only reads, so its handler is
    /// <see cref="NonTransactionalAttribute"/>. Under <c>AutoApplyTransactions</c> it would open an EF transaction and
    /// commit it with the caller's token: when the browser drops the request (TanStack Query cancels a check it no longer
    /// needs), the commit throws and EF logs «An error occurred using a transaction» for a read that changed nothing.
    /// A query handler names its message <c>query</c>; a handler that answers with a value nobody handles further is one.
    /// </summary>
    [Fact]
    public void Query_handlers_are_not_transactional()
    {
        var handlers = Solution.Modules
            .SelectMany(m => m.GetTypes())
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            .Where(m => m.Name is "Handle" or "HandleAsync" && m.GetParameters().Length > 0)
            .ToList();
        var handled = handlers.Select(m => m.GetParameters()[0].ParameterType).ToHashSet();

        var transactional = handlers
            .Where(m => m.GetParameters()[0].Name == "query")
            .Where(m => m.GetCustomAttribute<NonTransactionalAttribute>() is null && m.DeclaringType!.GetCustomAttribute<NonTransactionalAttribute>() is null)
            .Select(Name)
            .ToList();
        var unnamed = handlers
            .Where(m => m.GetParameters()[0].Name != "query")
            .Where(m => Response(m.ReturnType) is { } response && !handled.Contains(response) && Solution.Contracts.Contains(response.Assembly))
            .Select(Name)
            .ToList();

        Assert.True(transactional.Count == 0, "Mark the query handlers [NonTransactional]: " + string.Join(", ", transactional));
        Assert.True(unnamed.Count == 0, "These answer a query: name the message parameter `query` and mark them [NonTransactional]: " + string.Join(", ", unnamed));
    }

    private static Type? Response(Type type)
    {
        if (type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(Task<>) || type.GetGenericTypeDefinition() == typeof(ValueTask<>)))
        {
            type = type.GetGenericArguments()[0];
        }

        return type == typeof(void) || type == typeof(Task) || type == typeof(ValueTask) ? null : type;
    }

    private static string Name(MethodInfo method) => $"{method.DeclaringType!.Name}.{method.Name}({method.GetParameters()[0].ParameterType.Name})";
}
