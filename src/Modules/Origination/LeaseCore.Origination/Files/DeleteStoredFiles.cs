using LeaseCore.Infrastructure.Files;
using Microsoft.Extensions.Logging;

namespace LeaseCore.Origination.Files;

/// <summary>
/// CMN-2: delete the objects of uploads the application dropped. Cascaded by the save that dropped them and handled
/// from the module's durable queue after it commits: an object is never deleted for a save that rolled back.
/// </summary>
public sealed record DeleteStoredFiles(IReadOnlyList<string> StorageKeys);

public static class DeleteStoredFilesHandler
{
    public static async Task Handle(DeleteStoredFiles command, IFileStorage storage, ILogger<DeleteStoredFiles> logger, CancellationToken ct)
    {
        foreach (var key in command.StorageKeys)
        {
            try
            {
                await storage.DeleteAsync(key, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // Nothing refers to the object any more; an orphan in the bucket is harmless.
                logger.LogWarning(e, "Could not delete file {Key} from storage", key);
            }
        }
    }
}
