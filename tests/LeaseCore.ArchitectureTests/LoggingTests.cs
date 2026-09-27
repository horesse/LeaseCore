using System.Reflection;
using LeaseCore.Infrastructure.Notifications;
using LeaseCore.Infrastructure.Scoping;
using Microsoft.Extensions.Logging;

namespace LeaseCore.ArchitectureTests;

/// <summary>
/// Wolverine logs a failed handler under the message type's name, and Program filters those categories out: the
/// exception is logged once by whoever gets it (docs/logging.md). A logger named after a message type would be silenced
/// with them, so our own lines are named after the class that writes them or the entity they are about.
/// </summary>
public sealed class LoggingTests
{
    private static readonly Type[] InfrastructureMessages = [typeof(Notify), typeof(UnitMoved), typeof(UnitMoveCompleted)];

    [Fact]
    public void No_logger_is_named_after_a_message_type()
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        var violations = Solution.Modules.Append(Solution.Infrastructure)
            .SelectMany(a => a.GetTypes())
            .SelectMany(t => t.GetMethods(all).Cast<MethodBase>().Concat(t.GetConstructors(all)).Select(m => (Type: t, Method: m)))
            .SelectMany(x => x.Method.GetParameters().Select(p => (x.Type, x.Method, p.ParameterType)))
            .Where(x => x.ParameterType.IsGenericType && x.ParameterType.GetGenericTypeDefinition() == typeof(ILogger<>))
            .Where(x => IsMessage(x.ParameterType.GetGenericArguments()[0]))
            .Select(x => $"{x.Type.FullName}.{x.Method.Name}: {x.ParameterType.GetGenericArguments()[0].Name}")
            .Distinct()
            .ToList();

        Assert.True(violations.Count == 0, "Name the logger after the writing class or the entity: " + string.Join(", ", violations));
    }

    private static bool IsMessage(Type type) => Solution.Contracts.Contains(type.Assembly) || InfrastructureMessages.Contains(type);
}
