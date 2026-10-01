using System.Reflection;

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
}
