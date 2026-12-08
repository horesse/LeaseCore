using LeaseCore.Contracts.Contracts;
using LeaseCore.Infrastructure.Files;
using LeaseCore.Origination.Checking;
using LeaseCore.Origination.Domain;
using LeaseCore.Products.Contracts;

namespace LeaseCore.Origination.Endpoints;

/// <summary>ORG-20: a step the caller may take on an application; each is one endpoint.</summary>
public enum ApplicationAction
{
    /// <summary>Save the document and upload files (APP-3).</summary>
    Edit,
    Submit,

    /// <summary>Not offered to the author of the application (ORG-21).</summary>
    Approve,
    Reject,
    Withdraw,

    /// <summary>Conclude the contract (CTR-1).</summary>
    Conclude,
}

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

/// <summary>The register's stage cards: visible applications in one status.</summary>
public sealed record ApplicationStageCount(ApplicationStatus Status, int Count);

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

/// <param name="Internal">ORG-10: for staff only; partners do not see the file.</param>
public sealed record ApplicationFileDto(long Id, string Name, FileKind Kind, long Size, bool Internal, DateTimeOffset UploadedAt, string? UploadedByName);

/// <param name="Version">APP-3: the optimistic lock, also sent as the <c>ETag</c> header; send it back as <c>If-Match</c>.</param>
/// <param name="Files">Files uploaded to the application; the document links the ones that are part of it.</param>
/// <param name="CreatedByPartnerId">ORG-10: the partner that created the application, the only partner that may edit it.</param>
/// <param name="Actions">ORG-20: what the caller may do with the application now; the web app shows these buttons only.</param>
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
    long OwnerUnitId,
    long? CreatedByPartnerId,
    IReadOnlyList<ApplicationAction> Actions)
{
    public static ApplicationDto From(Application a) => From(a, a.Files);

    private static ApplicationDto From(Application a, IEnumerable<ApplicationFile> files) => new(
        a.Id,
        a.Number,
        a.Date,
        a.Status,
        a.DocumentVersion,
        a.ProductId,
        a.ProductName,
        a.ProductVersionId,
        a.ProductVersionNumber,
        a.Document,
        a.ClientName,
        files.OrderBy(f => f.Id).Select(f => new ApplicationFileDto(f.Id, f.Name, f.Kind, f.Size, f.Internal, f.UploadedAt, f.UploadedByName)).ToList(),
        a.History,
        a.CreatedByName,
        a.CreatedAt,
        a.UpdatedAt,
        a.OwnerUnitId,
        a.CreatedByPartnerId,
        []);

    /// <summary>ORG-10: what a partner sees: no internal files and no links to them.</summary>
    public static ApplicationDto ForPartner(Application a)
    {
        ArgumentNullException.ThrowIfNull(a);
        var dto = From(a, a.Files.Where(f => !f.Internal));
        return dto with { Document = dto.Document with { Files = dto.Document.FileList.Where(f => !f.Internal).ToList(), Leaseback = null, Collateral = null } };
    }
}

/// <param name="Document">Optional: the whole document right away, e.g. with the client picked on creation.</param>
public sealed record CreateApplicationRequest(long ProductId, ApplicationDocument? Document);

public sealed record SaveApplicationRequest(ApplicationDocument Document);

public sealed record BulkItemCheckTarget(int Index, IReadOnlyList<string> Characteristics);
public sealed record BulkItemCheckRequest(ApplicationDocument Document, IReadOnlyList<BulkItemCheckTarget> Targets);
public sealed record BulkItemCheckResult(IReadOnlyDictionary<string, string[]> Errors);

/// <param name="Comment">A note for the history; required to reject.</param>
public sealed record StatusActionRequest(string? Comment);

/// <param name="Errors">APP-4 errors by field path; empty when the application can go to review.</param>
/// <param name="Terms">FRM-6: rate, minimum advance and commission per item, once the terms are complete.</param>
/// <param name="AgentFeePercent">PRD-7: the product's agent fee, percent of the financed amount.</param>
public sealed record ApplicationCheckDto(IReadOnlyDictionary<string, string[]> Errors, IReadOnlyList<ItemTerms>? Terms, decimal AgentFeePercent = 0)
{
    public static ApplicationCheckDto From(ApplicationCheck check) => new(check.Errors, check.Terms, check.AgentFeePercent);
}

/// <summary>APP-6: the preliminary schedule of an application. Nothing of it is stored.</summary>
/// <param name="StartDate">The schedule starts today: the advance is due on it.</param>
/// <param name="Rates">Annual rate of each item, as the product computed it (FRM-6).</param>
/// <param name="SeasonalCoefficients">The product's coefficients, January to December, for a seasonal schedule.</param>
/// <param name="Warnings">What would stop the application at submission (APP-4); the schedule is built anyway.</param>
public sealed record SchedulePreviewDto(
    DateOnly StartDate,
    PaymentSchedule Schedule,
    IReadOnlyList<decimal> Rates,
    IReadOnlyList<decimal>? SeasonalCoefficients,
    decimal VatPercent,
    IReadOnlyList<string> Warnings);
