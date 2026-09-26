using LeaseCore.Infrastructure.Auditing;
using LeaseCore.Infrastructure.Files;

namespace LeaseCore.Origination.Domain;

/// <summary>
/// CMN-2: a file uploaded to an application by a request of its own. The application owns it: the file is read
/// through the application, so the application's visibility (ORG-4) applies to it. It becomes part of the
/// document when a save links it (APP-3); a save drops the files the document no longer links.
/// </summary>
public sealed class ApplicationFile : IAuditedPart
{
    Type IAuditedPart.AuditRootType => typeof(Application);

    long IAuditedPart.AuditRootId => ApplicationId;

    private ApplicationFile()
    {
    }

    public long Id { get; private set; }

    public long ApplicationId { get; private set; }

    public string Name { get; private set; } = null!;

    public FileKind Kind { get; private set; }

    public long Size { get; private set; }

    /// <summary>ORG-10: for staff only; partners neither list nor download it.</summary>
    public bool Internal { get; private set; }

    /// <summary>Object key in the file storage.</summary>
    public string StorageKey { get; private set; } = null!;

    public DateTimeOffset UploadedAt { get; private set; }

    public string? UploadedBy { get; private set; }

    public string? UploadedByName { get; private set; }

    public static ApplicationFile Create(long applicationId, string name, FileKind kind, long size, bool isInternal, Actor author, DateTimeOffset now) => new()
    {
        Internal = isInternal,
        ApplicationId = applicationId,
        Name = name.Length > 255 ? name[..255] : name,
        Kind = kind,
        Size = size,
        StorageKey = $"origination/applications/{applicationId}/{Guid.NewGuid():N}",
        UploadedAt = now,
        UploadedBy = author.Subject,
        UploadedByName = author.Name,
    };

    /// <summary>CMN-2 limits per application (section 5): at most 20 files and 100 MB together.</summary>
    public static void EnsureWithinLimits(IReadOnlyCollection<ApplicationFile> existing, long newSize)
    {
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
