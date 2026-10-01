using System.Security.Claims;
using LeaseCore.Informing.Domain;
using LeaseCore.Informing.Letters;
using LeaseCore.Informing.Persistence;
using LeaseCore.Infrastructure.Files;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Informing.Endpoints;

/// <summary>Letter templates with tags, and the files letters attach as they are. Staff read; <see cref="Policies.Informing"/> keeps them.</summary>
internal static class TemplateEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/informing").WithTags("Informing");

        group.MapGet("/templates", async (InformingDbContext db, CancellationToken ct) =>
            {
                var usage = await UsageAsync(db, ct);
                return (await db.Templates.AsNoTracking().OrderBy(t => t.Name).ToListAsync(ct))
                    .Select(t => new TemplateRow(t.Id, t.Name, t.Subject, Tags(t), usage[t.Id].Count(), t.UpdatedAt, t.UpdatedByName))
                    .ToList();
            })
            .RequireAuthorization(Policies.Staff);

        group.MapGet("/templates/{id:long}", async (long id, InformingDbContext db, CancellationToken ct) =>
            {
                var template = await FindAsync(db, id, ct);
                return ToDto(template, (await UsageAsync(db, ct))[id]);
            })
            .RequireAuthorization(Policies.Staff);

        group.MapPost("/templates/check", (TemplateRequest request) =>
                new TemplateCheckDto(
                    [.. TemplateText.Tags(request.Subject).Concat(TemplateText.Tags(request.Body)).Distinct(StringComparer.Ordinal)],
                    TemplateText.Unknown(request.Subject ?? string.Empty, request.Body ?? string.Empty, EventCatalog.AllTags)))
            .RequireAuthorization(Policies.Informing);

        group.MapPost("/templates", async (TemplateRequest request, InformingDbContext db, TimeProvider clock, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await CheckAsync(db, request, null, ct);
                var template = Template.Create(request.Name, request.Subject, request.Body, SubscriptionEndpoints.Author(user), clock.GetUtcNow());
                db.Templates.Add(template);
                await db.SaveChangesAsync(ct);
                return TypedResults.Created($"/api/informing/templates/{template.Id}", ToDto(template, []));
            })
            .RequireAuthorization(Policies.Informing);

        group.MapPut("/templates/{id:long}", async (long id, TemplateRequest request, InformingDbContext db, TimeProvider clock, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var template = await FindAsync(db, id, ct);
                await CheckAsync(db, request, id, ct);
                var usedBy = (await UsageAsync(db, ct))[id].ToList();
                foreach (var subscription in usedBy)
                {
                    var known = EventCatalog.For(subscription.Event).Fields.Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
                    if (TemplateText.Unknown(request.Subject, request.Body, known) is { Count: > 0 } unknown)
                    {
                        throw new DomainValidationException("Проверьте шаблон.", new Dictionary<string, string[]>
                        {
                            ["body"] = [$"Шаблоном пользуется подписка «{subscription.Name}», у её события нет тегов: {string.Join(", ", unknown.Select(t => $"{{{{{t}}}}}"))}."],
                        });
                    }
                }

                template.Update(request.Name, request.Subject, request.Body, SubscriptionEndpoints.Author(user), clock.GetUtcNow());
                await db.SaveChangesAsync(ct);
                return ToDto(template, usedBy);
            })
            .RequireAuthorization(Policies.Informing);

        group.MapDelete("/templates/{id:long}", async (long id, InformingDbContext db, CancellationToken ct) =>
            {
                var template = await FindAsync(db, id, ct);
                if ((await UsageAsync(db, ct))[id].FirstOrDefault() is { } user)
                {
                    throw new ConflictException($"Шаблоном пользуется подписка «{user.Name}».");
                }

                db.Templates.Remove(template);
                await db.SaveChangesAsync(ct);
                return TypedResults.NoContent();
            })
            .RequireAuthorization(Policies.Informing);

        group.MapGet("/files", async (InformingDbContext db, CancellationToken ct) =>
            {
                var used = (await db.Subscriptions.AsNoTracking().ToListAsync(ct))
                    .SelectMany(s => s.Attachments.Where(a => a.FileId is not null).Select(a => a.FileId!.Value))
                    .GroupBy(id => id)
                    .ToDictionary(g => g.Key, g => g.Count());
                return (await db.Files.AsNoTracking().OrderBy(f => f.Name).ToListAsync(ct))
                    .Select(f => new FileDto(f.Id, f.Name, f.Size, f.ContentType, f.UploadedAt, f.UploadedByName, used.GetValueOrDefault(f.Id)))
                    .ToList();
            })
            .RequireAuthorization(Policies.Staff);

        group.MapPost("/files", async (HttpRequest http, InformingDbContext db, IFileStorage storage, TimeProvider clock, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await using var upload = await FileUpload.ReadAsync(http, FileLimits.MaxFileBytes, ct);
                var file = AttachmentFile.Create(upload.Name, upload.Size, FileKinds.ContentType(upload.Kind), SubscriptionEndpoints.Author(user), clock.GetUtcNow());
                await using (var content = upload.OpenRead())
                {
                    await storage.PutAsync(file.StorageKey, content, file.ContentType, ct);
                }

                db.Files.Add(file);
                await db.SaveChangesAsync(ct);
                return TypedResults.Created($"/api/informing/files/{file.Id}", new FileDto(file.Id, file.Name, file.Size, file.ContentType, file.UploadedAt, file.UploadedByName, 0));
            })
            .DisableAntiforgery()
            .RequireAuthorization(Policies.Informing);

        group.MapGet("/files/{id:long}/content", async (long id, InformingDbContext db, IFileStorage storage, CancellationToken ct) =>
            {
                var file = await db.Files.AsNoTracking().SingleOrDefaultAsync(f => f.Id == id, ct) ?? throw new NotFoundException("Файл не найден.");
                return TypedResults.Stream(await storage.OpenAsync(file.StorageKey, ct), file.ContentType, file.Name);
            })
            .RequireAuthorization(Policies.Staff);

        group.MapDelete("/files/{id:long}", async (long id, InformingDbContext db, IFileStorage storage, CancellationToken ct) =>
            {
                var file = await db.Files.SingleOrDefaultAsync(f => f.Id == id, ct) ?? throw new NotFoundException("Файл не найден.");
                if ((await db.Subscriptions.AsNoTracking().ToListAsync(ct)).FirstOrDefault(s => s.Attachments.Any(a => a.FileId == id)) is { } user)
                {
                    throw new ConflictException($"Файл прикладывает подписка «{user.Name}».");
                }

                db.Files.Remove(file);
                await db.SaveChangesAsync(ct);
                await storage.DeleteAsync(file.StorageKey, ct);
                return TypedResults.NoContent();
            })
            .RequireAuthorization(Policies.Informing);
    }

    private static IReadOnlyList<string> Tags(Template t) =>
        [.. TemplateText.Tags(t.Subject).Concat(TemplateText.Tags(t.Body)).Distinct(StringComparer.Ordinal)];

    private static TemplateDto ToDto(Template t, IEnumerable<Subscription> usedBy) =>
        new(t.Id, t.Name, t.Subject, t.Body, Tags(t), [.. usedBy.Select(s => new UsageDto(s.Id, s.Name, s.Event))], t.UpdatedAt, t.UpdatedByName);

    private static async Task<ILookup<long, Subscription>> UsageAsync(InformingDbContext db, CancellationToken ct) =>
        (await db.Subscriptions.AsNoTracking().OrderBy(s => s.Name).ToListAsync(ct)).ToLookup(s => s.TemplateId);

    private static async Task<Template> FindAsync(InformingDbContext db, long id, CancellationToken ct) =>
        await db.Templates.SingleOrDefaultAsync(t => t.Id == id, ct) ?? throw new NotFoundException("Шаблон не найден.");

    private static async Task CheckAsync(InformingDbContext db, TemplateRequest request, long? id, CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            errors["name"] = ["Назовите шаблон."];
        }
        else if (request.Name.Trim().Length > Template.NameMaxLength)
        {
            errors["name"] = [$"Не длиннее {Template.NameMaxLength} символов."];
        }
        else
        {
            var name = request.Name.Trim();
            if (await db.Templates.AnyAsync(t => t.Name == name && t.Id != id, ct))
            {
                errors["name"] = ["Шаблон с таким названием уже есть."];
            }
        }

        if (string.IsNullOrWhiteSpace(request.Subject))
        {
            errors["subject"] = ["Напишите тему письма."];
        }
        else if (request.Subject.Trim().Length > Template.SubjectMaxLength)
        {
            errors["subject"] = [$"Не длиннее {Template.SubjectMaxLength} символов."];
        }
        else if (TemplateText.Unknown(request.Subject, string.Empty, EventCatalog.AllTags) is { Count: > 0 } unknown)
        {
            errors["subject"] = [$"Таких тегов нет: {string.Join(", ", unknown.Select(t => $"{{{{{t}}}}}"))}."];
        }

        if (string.IsNullOrWhiteSpace(request.Body))
        {
            errors["body"] = ["Напишите текст письма."];
        }
        else if (request.Body.Trim().Length > Template.BodyMaxLength)
        {
            errors["body"] = [$"Не длиннее {Template.BodyMaxLength} символов."];
        }
        else if (TemplateText.Unknown(string.Empty, request.Body, EventCatalog.AllTags) is { Count: > 0 } unknown)
        {
            errors["body"] = [$"Таких тегов нет: {string.Join(", ", unknown.Select(t => $"{{{{{t}}}}}"))}."];
        }

        if (errors.Count > 0)
        {
            throw new DomainValidationException("Проверьте шаблон.", errors);
        }
    }
}
