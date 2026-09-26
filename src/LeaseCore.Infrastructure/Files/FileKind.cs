using System.IO.Compression;

namespace LeaseCore.Infrastructure.Files;

/// <summary>The file types LeaseCore accepts (section 5, «Файлы»): pdf, jpg, png, docx, xlsx.</summary>
public enum FileKind
{
    Pdf = 1,
    Jpeg,
    Png,
    Docx,
    Xlsx,
}

/// <summary>
/// Detects the type of a file by its signature, never by its name or the browser's content type (section 5).
/// docx and xlsx are both zip packages, so they are told apart by the part the package starts from.
/// </summary>
public static class FileKinds
{
    private static readonly byte[] Pdf = "%PDF-"u8.ToArray();
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] Zip = [0x50, 0x4B, 0x03, 0x04];

    public static string ContentType(FileKind kind) => kind switch
    {
        FileKind.Pdf => "application/pdf",
        FileKind.Jpeg => "image/jpeg",
        FileKind.Png => "image/png",
        FileKind.Docx => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        _ => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
    };

    /// <summary>The allowed types as a user reads them, for error messages.</summary>
    public const string AllowedList = "pdf, jpg, png, docx, xlsx";

    /// <summary>The type of the content, or <c>null</c> when it is none of the allowed ones. Leaves the stream at 0.</summary>
    public static FileKind? Detect(Stream content)
    {
        ArgumentNullException.ThrowIfNull(content);
        Span<byte> head = stackalloc byte[8];
        content.Position = 0;
        var read = content.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        head = head[..read];
        content.Position = 0;

        FileKind? kind = head.StartsWith(Pdf) ? FileKind.Pdf
            : head.StartsWith(Jpeg) ? FileKind.Jpeg
            : head.StartsWith(Png) ? FileKind.Png
            : head.StartsWith(Zip) ? OfficePackage(content)
            : null;
        content.Position = 0;
        return kind;
    }

    private static FileKind? OfficePackage(Stream content)
    {
        try
        {
            using var zip = new ZipArchive(content, ZipArchiveMode.Read, leaveOpen: true);
            if (zip.GetEntry("[Content_Types].xml") is null)
            {
                return null;
            }

            return zip.GetEntry("word/document.xml") is not null ? FileKind.Docx
                : zip.GetEntry("xl/workbook.xml") is not null ? FileKind.Xlsx
                : null;
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }
}
