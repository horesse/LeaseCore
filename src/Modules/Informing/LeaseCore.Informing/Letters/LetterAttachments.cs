using LeaseCore.Billing.Contracts;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Informing.Domain;
using LeaseCore.Informing.Persistence;
using LeaseCore.Infrastructure.Files;
using LeaseCore.Infrastructure.Pdf;
using LeaseCore.Products.Contracts;
using LeaseCore.SharedKernel.Errors;
using Wolverine;

namespace LeaseCore.Informing.Letters;

/// <summary>A file of a letter before it is stored.</summary>
public sealed record AttachmentContent(string Name, string ContentType, byte[] Content);

/// <summary>Builds what a subscription attaches: the contract's documents printed for the client, the reconciliation act, an uploaded file.</summary>
internal sealed class LetterAttachments(IMessageBus bus, IPdfConverter pdf, IFileStorage storage, InformingDbContext db)
{
    public const string Docx = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

    public static string Describe(AttachmentKind kind) => kind switch
    {
        AttachmentKind.Contract => "Договор",
        AttachmentKind.SupplementaryAgreement => "Допсоглашение",
        AttachmentKind.Schedule => "График платежей",
        AttachmentKind.ReconciliationAct => "Акт сверки",
        _ => "Файл",
    };

    /// <summary>Every attachment of the letter; throws <see cref="DomainException"/> with the reason when one cannot be built.</summary>
    public async Task<IReadOnlyList<AttachmentContent>> BuildAsync(
        IReadOnlyList<AttachmentSpec> specs, InformingContract contract, DateOnly today, CancellationToken ct)
    {
        var files = new List<AttachmentContent>();
        foreach (var spec in specs)
        {
            try
            {
                files.Add(await BuildAsync(spec, contract, today, ct));
            }
            catch (DomainException e)
            {
                throw new DomainException($"Вложение «{Describe(spec.Kind)}» не сформировано: {e.Message}");
            }
        }

        return files;
    }

    private async Task<AttachmentContent> BuildAsync(AttachmentSpec spec, InformingContract contract, DateOnly today, CancellationToken ct)
    {
        if (spec.Kind == AttachmentKind.File)
        {
            var file = await db.Files.FindAsync([spec.FileId], ct) ?? throw new DomainException("файл удалён.");
            await using var stream = await storage.OpenAsync(file.StorageKey, ct);
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, ct);
            return new AttachmentContent(file.Name, file.ContentType, buffer.ToArray());
        }

        var (name, docx) = spec.Kind switch
        {
            AttachmentKind.ReconciliationAct => await ActAsync(contract, today, ct),
            _ => await DocumentAsync(contract.Id, spec.Kind, ct),
        };
        if (spec.Format == AttachmentFormat.Pdf)
        {
            return new AttachmentContent(Path.ChangeExtension(name, ".pdf"), "application/pdf", await pdf.ConvertDocxAsync(docx, name, ct));
        }

        return new AttachmentContent(name, Docx, docx);
    }

    private async Task<(string, byte[])> ActAsync(InformingContract contract, DateOnly today, CancellationToken ct)
    {
        var act = await bus.InvokeAsync<RenderedReconciliationAct>(new RenderReconciliationAct(contract.Id, contract.SignedOn, today), ct);
        return (act.FileName, act.Content);
    }

    private async Task<(string, byte[])> DocumentAsync(long contractId, AttachmentKind kind, CancellationToken ct)
    {
        var type = kind switch
        {
            AttachmentKind.Contract => DocumentType.Contract,
            AttachmentKind.SupplementaryAgreement => DocumentType.SupplementaryAgreement,
            _ => DocumentType.Schedule,
        };
        var document = await bus.InvokeAsync<RenderedContractDocument>(new RenderContractDocument(contractId, type), ct);
        return (document.FileName, document.Content);
    }
}
