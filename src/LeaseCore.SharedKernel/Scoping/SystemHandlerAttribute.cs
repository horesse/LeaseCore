namespace LeaseCore.SharedKernel.Scoping;

/// <summary>
/// Marks a system handler (penalties, statement import) that may bypass the
/// visibility filter with <c>IgnoreQueryFilters</c>. Enforced by an architecture test (ORG-5).
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class SystemHandlerAttribute(string reason) : Attribute
{
    public string Reason { get; } = reason;
}
