using LeaseCore.Infrastructure.Files;
using LeaseCore.Origination.Checking;
using LeaseCore.Origination.Domain;
using LeaseCore.Products.Contracts;

namespace LeaseCore.Origination.Endpoints;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

public sealed record ApplicationListItem(
    long Id,
    string Number,
    DateOnly Date,
    ApplicationStatus Status,
    long ProductId,
    string ProductName,
    int ProductVersionNumber,
    long? ClientId,
    string? ClientName,
    decimal? TotalCost,
    string? Currency,
    long OwnerUnitId,
    DateTimeOffset UpdatedAt);

public sealed record ApplicationFileDto(long Id, string Name, FileKind Kind, long Size, DateTimeOffset UploadedAt, string? UploadedByName);

/// <param name="Version">APP-3: the optimistic lock, also sent as the <c>ETag</c> header; send it back as <c>If-Match</c>.</param>
/// <param name="Files">Files uploaded to the application; the document links the ones that are part of it.</param>
public sealed record ApplicationDto(
    long Id,
    string Number,
    DateOnly Date,
    ApplicationStatus Status,
    int Version,
    long ProductId,
    string ProductName,
    long ProductVersionId,
    int ProductVersionNumber,
    ApplicationDocument Document,
    string? ClientName,
    IReadOnlyList<ApplicationFileDto> Files,
    IReadOnlyList<StatusChange> History,
    string? CreatedByName,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    long OwnerUnitId)
{
    public static ApplicationDto From(Application a, IEnumerable<ApplicationFile> files) => new(
        a.Id,
        a.Number,
        a.Date,
        a.Status,
        a.Version,
        a.ProductId,
        a.ProductName,
        a.ProductVersionId,
        a.ProductVersionNumber,
        a.Document,
        a.ClientName,
        files.OrderBy(f => f.Id).Select(f => new ApplicationFileDto(f.Id, f.Name, f.Kind, f.Size, f.UploadedAt, f.UploadedByName)).ToList(),
        a.History,
        a.CreatedByName,
        a.CreatedAt,
        a.UpdatedAt,
        a.OwnerUnitId);
}

/// <param name="Document">Optional: the whole document right away, e.g. with the client picked on creation.</param>
public sealed record CreateApplicationRequest(long ProductId, ApplicationDocument? Document);

public sealed record SaveApplicationRequest(ApplicationDocument Document);

/// <param name="Comment">A note for the history; required to reject.</param>
public sealed record StatusActionRequest(string? Comment);

/// <param name="Errors">APP-4 errors by field path; empty when the application can go to review.</param>
/// <param name="Terms">FRM-6: rate, minimum advance and commission per item, once the terms are complete.</param>
public sealed record ApplicationCheckDto(IReadOnlyDictionary<string, string[]> Errors, IReadOnlyList<ItemTerms>? Terms)
{
    public static ApplicationCheckDto From(ApplicationCheck check) => new(check.Errors, check.Terms);
}
