using LeaseCore.Infrastructure.Files;
using Microsoft.Extensions.Logging;
using Wolverine;

namespace LeaseCore.Parties.Files;

/// <summary>
/// CMN-2: delete the stored object of a file the party dropped. Cascaded by the save that dropped it and handled from a
/// durable local queue after it commits: an object is never deleted for a save that rolled back.
/// </summary>
public sealed record DeletePartyFile(string StorageKey);

public static class DeletePartyFileHandler
{
    public static async Task Handle(DeletePartyFile command, IFileStorage storage, ILogger<DeletePartyFile> logger, CancellationToken ct)
    {
        try
        {
            await storage.DeleteAsync(command.StorageKey, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Nothing refers to the object any more; an orphan in the bucket is harmless.
            PartiesLog.StoredFileNotDeleted(logger, e, command.StorageKey);
        }
    }
}

internal sealed class PartyFilesQueue : IWolverineExtension
{
    public const string Queue = "parties-files";

    public void Configure(WolverineOptions options) => options.PublishMessage<DeletePartyFile>().ToLocalQueue(Queue);
}
