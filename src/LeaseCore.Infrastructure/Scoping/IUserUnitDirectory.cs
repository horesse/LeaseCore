namespace LeaseCore.Infrastructure.Scoping;

/// <summary>Finds the org unit of a signed-in user by the <c>sub</c> claim (ORG-5). Implemented by Parties.</summary>
public interface IUserUnitDirectory
{
    Task<UserUnit?> FindAsync(string subject, CancellationToken cancellationToken);

    /// <summary>Drops the cached unit after a transfer (ORG-2).</summary>
    Task InvalidateAsync(string subject, CancellationToken cancellationToken);
}

public sealed record UserUnit(long UnitId, string Path);
