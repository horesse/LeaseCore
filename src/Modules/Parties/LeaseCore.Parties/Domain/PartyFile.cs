using LeaseCore.Infrastructure.Auditing;
using LeaseCore.Infrastructure.Files;

namespace LeaseCore.Parties.Domain;

/// <summary>
/// CMN-2: a file of a party (the «Файлы» tab): a charter, a power of attorney, the agreement with a partner. The content
/// is in the storage under <see cref="StorageKey"/>; read and written through the party, so visible exactly when it is.
/// </summary>
public sealed class PartyFile : IAuditedPart
{
    private PartyFile()
    {
    }

    public long Id { get; private set; }

    public long PartyId { get; private set; }

    public string Name { get; private set; } = null!;

    public FileKind Kind { get; private set; }

    public long Size { get; private set; }

    public string StorageKey { get; private set; } = null!;

    public DateTimeOffset UploadedAt { get; private set; }

    public string? UploadedBy { get; private set; }

    public string? UploadedByName { get; private set; }

    public static PartyFile Create(long partyId, string name, FileKind kind, long size, string? by, string? byName, DateTimeOffset at) => new()
    {
        PartyId = partyId,
        Name = name,
        Kind = kind,
        Size = size,
        StorageKey = $"parties/{partyId}/{Guid.NewGuid():N}",
        UploadedAt = at,
        UploadedBy = by,
        UploadedByName = byName,
    };

    Type IAuditedPart.AuditRootType => typeof(Party);

    long IAuditedPart.AuditRootId => PartyId;
}
