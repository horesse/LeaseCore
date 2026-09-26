namespace LeaseCore.SharedKernel.Errors;

/// <summary>A business rule was violated. Mapped to HTTP 422 with the message shown to the user.</summary>
public class DomainException(string message) : Exception(message);

/// <summary>The request conflicts with existing data (duplicate, overlapping period). Mapped to HTTP 409.</summary>
public sealed class ConflictException(string message) : DomainException(message);

/// <summary>The resource does not exist or is not visible to the caller. Mapped to HTTP 404.</summary>
public sealed class NotFoundException(string message) : DomainException(message);

/// <summary>The caller may not do this with this record (ORG-8, ORG-10), although the endpoint is open to its role. Mapped to HTTP 403.</summary>
public sealed class ForbiddenException(string message) : DomainException(message);

/// <summary>
/// Several business rules were violated at once. Mapped to HTTP 422 with <paramref name="errors"/> keyed by the
/// path of the field, e.g. <c>rules[0].condition</c>, so the form can show each error next to its field.
/// </summary>
public sealed class DomainValidationException(string message, IReadOnlyDictionary<string, string[]> errors) : DomainException(message)
{
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;
}
