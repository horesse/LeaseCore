using System.Security.Claims;
using LeaseCore.Informing.Domain;
using LeaseCore.Informing.Letters;
using LeaseCore.Informing.Mail;
using LeaseCore.Informing.Persistence;
using LeaseCore.Infrastructure.Files;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using LeaseCore.SharedKernel.Tenancy;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Wolverine;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Informing.Endpoints;

/// <summary>Letter templates with tags, and the files letters attach as they are. Staff read; <see cref="Policies.InformingWrite"/> keeps them.</summary>
[Tags("Informing")]
[RequiresFeature(Features.Informing)]
public static class TemplateEndpoints
{
    [NonTransactional]
    [WolverineGet("/api/informing/templates")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<List<TemplateRow>> List(InformingDbContext db, CancellationToken ct)
    {
        var usage = await UsageAsync(db, ct);
        return (await db.Templates.AsNoTracking().OrderBy(t => t.Name).ToListAsync(ct))
            .Select(t => new TemplateRow(
                t.Id, t.Name, t.Subject, Tags(t), usage[t.Id].Count(), t.UpdatedAt, t.UpdatedByName,
                [.. usage[t.Id].Select(s => s.Name)],
                [.. usage[t.Id].SelectMany(s => s.Attachments).Select(a => LetterAttachments.Describe(a.Kind)).Distinct(StringComparer.Ordinal)]))
            .ToList();
    }

    [NonTransactional]
    [WolverineGet("/api/informing/templates/{id:long}")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<TemplateDto> Get(long id, InformingDbContext db, CancellationToken ct)
    {
        var template = await FindAsync(db, id, ct);
        return ToDto(template, (await UsageAsync(db, ct))[id]);
    }

    [WolverinePost("/api/informing/templates/check")]
    [Authorize(Policy = Policies.InformingWrite)]
    public static TemplateCheckDto Check(TemplateRequest request) =>
        new TemplateCheckDto(
            [.. TemplateText.Tags(request.Subject).Concat(TemplateText.Tags(request.Body)).Distinct(StringComparer.Ordinal)],
            TemplateText.Unknown(request.Subject ?? string.Empty, request.Body ?? string.Empty, EventCatalog.AllTags));

    /// <summary>
    /// Design I4, «Как увидит клиент»: the subject and text as they stand in the editor, with the data of a real contract
    /// for <see cref="TemplatePreviewRequest.Event"/>, and the signature of the settings. A read by POST.
    /// </summary>
    [WolverinePost("/api/informing/templates/preview")]
    [Authorize(Policy = Policies.InformingWrite)]
    public static async Task<TemplatePreviewDto> Preview(
        TemplatePreviewRequest request, InformingDbContext db, IMessageBus bus, UnitScope scope, TimeProvider clock, CancellationToken ct)
    {
        var (preview, _) = await PreviewAsync(request, db, bus, scope, clock, ct);
        return preview;
    }

    /// <summary>Design I4, «Отправить себе»: the previewed letter to the caller's own address, marked as a test.</summary>
    [WolverinePost("/api/informing/templates/test")]
    [Authorize(Policy = Policies.InformingWrite)]
    public static async Task<NoContent> SendToSelf(
        TemplatePreviewRequest request, InformingDbContext db, IMessageBus bus, UnitScope scope, TimeProvider clock, ClaimsPrincipal user, IMailSender mail,
        CancellationToken ct)
    {
        var email = user.FindFirst("email")?.Value;
        if (email is null || !MimeKit.MailboxAddress.TryParse(email, out _))
        {
            throw new DomainException("У вашей учётной записи нет адреса электронной почты.");
        }

        var (preview, settings) = await PreviewAsync(request, db, bus, scope, clock, ct);
        if (preview.Subject is null || preview.Body is null)
        {
            throw new DomainException(preview.Problem ?? "Письмо по этому договору не собрать.");
        }

        try
        {
            await mail.SendAsync(LetterDispatcher.Message(settings, email, $"[Тест] {preview.Subject}", preview.Body, []), ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            throw new DomainException($"Почтовый сервер не принял письмо: {e.Message}");
        }

        return TypedResults.NoContent();
    }

    [WolverinePost("/api/informing/templates")]
    [Authorize(Policy = Policies.InformingWrite)]
    public static async Task<Created<TemplateDto>> Create(
        TemplateRequest request, InformingDbContext db, TimeProvider clock, ClaimsPrincipal user, CancellationToken ct)
    {
        await CheckAsync(db, request, null, ct);
        var template = Template.Create(request.Name, request.Subject, request.Body, SubscriptionEndpoints.Author(user), clock.GetUtcNow());
        db.Templates.Add(template);
        await db.SaveChangesAsync(ct);
        return TypedResults.Created($"/api/informing/templates/{template.Id}", ToDto(template, []));
    }

    [WolverinePut("/api/informing/templates/{id:long}")]
    [Authorize(Policy = Policies.InformingWrite)]
    public static async Task<TemplateDto> Update(
        long id, TemplateRequest request, InformingDbContext db, TimeProvider clock, ClaimsPrincipal user, CancellationToken ct)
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
    }

    [WolverineDelete("/api/informing/templates/{id:long}")]
    [Authorize(Policy = Policies.InformingWrite)]
    public static async Task<NoContent> Delete(
        long id, InformingDbContext db, CancellationToken ct)
    {
        var template = await FindAsync(db, id, ct);
        if ((await UsageAsync(db, ct))[id].FirstOrDefault() is { } user)
        {
            throw new ConflictException($"Шаблоном пользуется подписка «{user.Name}».");
        }

        db.Templates.Remove(template);
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }

    [NonTransactional]
    [WolverineGet("/api/informing/files")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<List<FileDto>> ListFiles(InformingDbContext db, CancellationToken ct)
    {
        var used = (await db.Subscriptions.AsNoTracking().ToListAsync(ct))
            .SelectMany(s => s.Attachments.Where(a => a.FileId is not null).Select(a => a.FileId!.Value))
            .GroupBy(id => id)
            .ToDictionary(g => g.Key, g => g.Count());
        return (await db.Files.AsNoTracking().OrderBy(f => f.Name).ToListAsync(ct))
            .Select(f => new FileDto(f.Id, f.Name, f.Size, f.ContentType, f.UploadedAt, f.UploadedByName, used.GetValueOrDefault(f.Id)))
            .ToList();
    }

    [WolverinePost("/api/informing/files")]
    [Authorize(Policy = Policies.InformingWrite)]
    public static async Task<Created<FileDto>> UploadFile(
        HttpRequest http, InformingDbContext db, IFileStorage storage, TimeProvider clock, ClaimsPrincipal user, CancellationToken ct)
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
    }

    [NonTransactional]
    [WolverineGet("/api/informing/files/{id:long}/content")]
    [Authorize(Policy = Policies.Staff)]
    public static async Task<FileStreamHttpResult> DownloadFile(
        long id, InformingDbContext db, IFileStorage storage, CancellationToken ct)
    {
        var file = await db.Files.AsNoTracking().SingleOrDefaultAsync(f => f.Id == id, ct) ?? throw new NotFoundException("Файл не найден.");
        return TypedResults.Stream(await storage.OpenAsync(file.StorageKey, ct), file.ContentType, file.Name);
    }

    [WolverineDelete("/api/informing/files/{id:long}")]
    [Authorize(Policy = Policies.InformingWrite)]
    public static async Task<NoContent> DeleteFile(
        long id, InformingDbContext db, IFileStorage storage, CancellationToken ct)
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
    }

    private static IReadOnlyList<string> Tags(Template t) =>
        [.. TemplateText.Tags(t.Subject).Concat(TemplateText.Tags(t.Body)).Distinct(StringComparer.Ordinal)];

    private static TemplateDto ToDto(Template t, IEnumerable<Subscription> usedBy) =>
        new(t.Id, t.Name, t.Subject, t.Body, Tags(t), [.. usedBy.Select(s => new UsageDto(s.Id, s.Name, s.Event))], t.UpdatedAt, t.UpdatedByName);

    private static async Task<(TemplatePreviewDto Preview, InformingSettings Settings)> PreviewAsync(
        TemplatePreviewRequest request, InformingDbContext db, IMessageBus bus, UnitScope scope, TimeProvider clock, CancellationToken ct)
    {
        var definition = EventCatalog.Events.FirstOrDefault(e => e.Event == request.Event) ?? throw new DomainException("Выберите событие.");
        var settings = await LetterReader.SettingsAsync(db, clock, ct);
        var facts = await SubscriptionEndpoints.FactsAsync(db, bus, scope, clock, request.Event, request.Contract, ct);
        var subject = request.Subject ?? string.Empty;
        var body = request.Body ?? string.Empty;
        var known = definition.Fields.Select(f => f.Name).ToHashSet(StringComparer.Ordinal);
        var unknown = TemplateText.Unknown(subject, body, known);
        var sender = $"{settings.SenderName} <{settings.SenderAddress}>";
        if (facts.Tags is not { } tags)
        {
            return (new TemplatePreviewDto(facts.Contract.Number, facts.Contract.ClientName, sender, facts.Recipient, null, null, [], unknown, facts.Problem), settings);
        }

        var used = TemplateText.Tags(subject).Concat(TemplateText.Tags(body)).Distinct(StringComparer.Ordinal).ToList();
        var empty = used.Where(t => known.Contains(t) && string.IsNullOrWhiteSpace(tags.GetValueOrDefault(t))).ToList();
        return (new TemplatePreviewDto(
            facts.Contract.Number,
            facts.Contract.ClientName,
            sender,
            facts.Recipient,
            TemplateText.Render(subject, tags),
            LetterDispatcher.WithSignature(TemplateText.Render(body, tags), settings.Signature),
            empty,
            unknown,
            facts.Recipient is null ? "У клиента нет адреса электронной почты: письмо не уйдёт." : null), settings);
    }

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
