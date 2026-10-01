using System.Globalization;
using LeaseCore.Infrastructure.Files;

namespace LeaseCore.Origination.Domain;

/// <summary>
/// CMN-2: a file uploaded to an application by a request of its own. The application owns it: the file is read
/// through the application, so the application's visibility (ORG-4) applies to it. It becomes part of the document
/// when a save links it (APP-3); a save drops the files the document no longer links.
/// </summary>
/// <param name="Internal">ORG-10: for staff only; partners neither list nor download it.</param>
/// <param name="StorageKey">Object key in the file storage.</param>
public sealed record ApplicationFile(
    long Id, string Name, FileKind Kind, long Size, bool Internal, string StorageKey, DateTimeOffset UploadedAt, string? UploadedBy, string? UploadedByName)
{
    public static string StorageKeyFor(long applicationId) =>
        $"origination/applications/{applicationId.ToString(CultureInfo.InvariantCulture)}/{Guid.NewGuid():N}";

    /// <summary>CMN-2 limits per application (section 5): at most 20 files and 100 MB together.</summary>
    public static void EnsureWithinLimits(IReadOnlyCollection<ApplicationFile> existing, long newSize)
    {
        ArgumentNullException.ThrowIfNull(existing);
        if (existing.Count + 1 > FileLimits.MaxFilesPerOwner)
        {
            throw new SharedKernel.Errors.DomainException($"К заявлению можно приложить не больше {FileLimits.MaxFilesPerOwner} файлов.");
        }

        if (existing.Sum(f => f.Size) + newSize > FileLimits.MaxBytesPerOwner)
        {
            throw new SharedKernel.Errors.DomainException(
                $"Файлы заявления вместе не могут быть больше {FileLimits.Megabytes(FileLimits.MaxBytesPerOwner)}.");
        }
    }
}
