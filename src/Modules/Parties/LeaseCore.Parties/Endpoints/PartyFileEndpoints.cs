using LeaseCore.Infrastructure.Files;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Infrastructure.Security;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Files;
using LeaseCore.Parties.Persistence;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Wolverine;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Parties.Endpoints;

public sealed record PartyFileDto(long Id, string Name, FileKind Kind, long Size, DateTimeOffset UploadedAt, string? UploadedByName);

/// <summary>
/// CMN-2, design P4: the «Файлы» tab of a party: charters, extracts, powers of attorney, agreements with a partner. As
/// subject to the party's visibility and the permission to read personal data in its unit.
/// </summary>
[Tags("Parties")]
public static class PartyFileEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/parties/{id:long}/files")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<Results<Ok<List<PartyFileDto>>, NotFound>> List(
        long id, PartiesDbContext db, HttpContext http, CancellationToken ct)
    {
        if (await FindWithFileAccessAsync(id, db, http, ct) is null)
        {
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(await db.PartyFiles.AsNoTracking()
            .Where(f => f.PartyId == id)
            .OrderByDescending(f => f.UploadedAt).ThenByDescending(f => f.Id)
            .Select(f => new PartyFileDto(f.Id, f.Name, f.Kind, f.Size, f.UploadedAt, f.UploadedByName))
            .ToListAsync(ct));
    }

    // CMN-2: an upload is a request of its own; a power of attorney or an agreement links the file by its id.
    [WolverinePost("/api/parties/{id:long}/files")]
    [Authorize(Policy = Policies.PartyWrite)]
    public static async Task<Results<Created<PartyFileDto>, NotFound>> Upload(
        long id, HttpRequest http, PartiesDbContext db, IFileStorage storage, UnitScope scope, TimeProvider clock, CancellationToken ct)
    {
        var party = await FindWithFileAccessAsync(id, db, http.HttpContext, ct);
        if (party is null)
        {
            return TypedResults.NotFound();
        }

        scope.EnsureWritable(party.OwnerUnitPath.ToString());
        await using var upload = await FileUpload.ReadAsync(http, FileLimits.MaxFileBytes, ct);
        var files = await db.PartyFiles.Where(f => f.PartyId == id).Select(f => f.Size).ToListAsync(ct);
        if (files.Count >= FileLimits.MaxFilesPerOwner || files.Sum() + upload.Size > FileLimits.MaxBytesPerOwner)
        {
            throw new DomainException(
                $"У лица не больше {FileLimits.MaxFilesPerOwner} файлов и {FileLimits.Megabytes(FileLimits.MaxBytesPerOwner)} всего.");
        }

        var user = http.HttpContext.User;
        var file = PartyFile.Create(
            id, upload.Name, upload.Kind, upload.Size, user.FindFirst("sub")?.Value, user.FindFirst("name")?.Value ?? user.Identity?.Name,
            clock.GetUtcNow());
        await using (var content = upload.OpenRead())
        {
            await storage.PutAsync(file.StorageKey, content, FileKinds.ContentType(file.Kind), ct);
        }

        try
        {
            db.PartyFiles.Add(file);
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            await storage.DeleteAsync(file.StorageKey, CancellationToken.None);
            throw;
        }

        return TypedResults.Created(
            $"/api/parties/{id}/files/{file.Id}", new PartyFileDto(file.Id, file.Name, file.Kind, file.Size, file.UploadedAt, file.UploadedByName));
    }

    [NonTransactional]
    [WolverineGet("/api/parties/{id:long}/files/{fileId:long}")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<Results<FileStreamHttpResult, NotFound>> Download(
        long id, long fileId, PartiesDbContext db, IFileStorage storage, HttpContext http, CancellationToken ct)
    {
        var visible = await FindWithFileAccessAsync(id, db, http, ct) is not null;
        var file = visible ? await db.PartyFiles.AsNoTracking().SingleOrDefaultAsync(f => f.Id == fileId && f.PartyId == id, ct) : null;
        if (file is null)
        {
            return TypedResults.NotFound();
        }

        var content = await storage.OpenAsync(file.StorageKey, ct);
        SecurityLog.ProtectedResponse(http, "download", "party-file", id, fileId);
        return TypedResults.Stream(content, FileKinds.ContentType(file.Kind), file.Name);
    }

    [WolverineDelete("/api/parties/{id:long}/files/{fileId:long}")]
    [Authorize(Policy = Policies.PartyWrite)]
    public static async Task<(Results<NoContent, NotFound>, OutgoingMessages)> Delete(
        long id, long fileId, PartiesDbContext db, UnitScope scope, HttpContext http, CancellationToken ct)
    {
        var party = await FindWithFileAccessAsync(id, db, http, ct);
        var file = party is null ? null : await db.PartyFiles.SingleOrDefaultAsync(f => f.Id == fileId && f.PartyId == id, ct);
        if (file is null)
        {
            return (TypedResults.NotFound(), []);
        }

        scope.EnsureWritable(party!.OwnerUnitPath.ToString());
        var powers = await db.OrgEmployees.AsNoTracking().Where(e => e.OrganizationId == id).Select(e => e.PowerOfAttorney).ToListAsync(ct);
        var linked = party.Partner?.AgreementFileId == fileId || powers.Any(p => p?.FileId == fileId);
        if (linked)
        {
            throw new ConflictException("Этот файл приложен к доверенности или к договору с партнёром: сначала замените его там.");
        }

        db.PartyFiles.Remove(file);
        await db.SaveChangesAsync(ct);
        return (TypedResults.NoContent(), [new DeletePartyFile(file.StorageKey)]);
    }

    private static async Task<Party?> FindWithFileAccessAsync(long id, PartiesDbContext db, HttpContext http, CancellationToken ct)
    {
        var party = await db.Parties.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, ct);
        return party is not null && SensitiveDataMasking.CanReadSensitive(http, party.OwnerUnitPath.ToString()) ? party : null;
    }
}
