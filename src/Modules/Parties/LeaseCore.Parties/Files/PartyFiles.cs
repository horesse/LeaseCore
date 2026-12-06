using LeaseCore.Infrastructure.Files;
using Wolverine;

namespace LeaseCore.Parties.Files;

/// <summary>
/// CMN-2: delete the stored object of a file the party dropped. Cascaded by the save that dropped it and handled from a
/// durable local queue after it commits: an object is never deleted for a save that rolled back.
/// </summary>
public sealed record DeletePartyFile(string StorageKey);

public static class DeletePartyFileHandler
{
    public static Task Handle(DeletePartyFile command, IFileStorage storage, CancellationToken ct) =>
        storage.DeleteAsync(command.StorageKey, ct);
}

internal sealed class PartyFilesQueue : IWolverineExtension
{
    public const string Queue = "parties-files";

    public void Configure(WolverineOptions options) => options.PublishMessage<DeletePartyFile>().ToLocalQueue(Queue);
}
