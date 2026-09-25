namespace LeaseCore.SharedKernel.Errors;

/// <summary>A business rule was violated. Mapped to HTTP 422 with the message shown to the user.</summary>
public class DomainException(string message) : Exception(message);

/// <summary>The request conflicts with existing data (duplicate, overlapping period). Mapped to HTTP 409.</summary>
public sealed class ConflictException(string message) : DomainException(message);

/// <summary>The resource does not exist or is not visible to the caller. Mapped to HTTP 404.</summary>
public sealed class NotFoundException(string message) : DomainException(message);
