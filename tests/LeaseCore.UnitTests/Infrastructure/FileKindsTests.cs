using System.IO.Compression;
using System.Text;
using LeaseCore.Infrastructure.Files;

namespace LeaseCore.UnitTests.Infrastructure;

/// <summary>Section 5: the type of a file is checked by its signature, not by its name.</summary>
public sealed class FileKindsTests
{
    [Theory]
    [InlineData(new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D, 0x31, 0x2E, 0x37 }, FileKind.Pdf)]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10 }, FileKind.Jpeg)]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00 }, FileKind.Png)]
    public void Signature_gives_the_type(byte[] head, FileKind kind)
    {
        using var content = new MemoryStream(head);

        Assert.Equal(kind, FileKinds.Detect(content));
        Assert.Equal(0, content.Position);
    }

    [Theory]
    [InlineData("word/document.xml", FileKind.Docx)]
    [InlineData("xl/workbook.xml", FileKind.Xlsx)]
    public void Office_package_is_told_apart_by_its_main_part(string part, FileKind kind)
    {
        using var content = Package("[Content_Types].xml", part);

        Assert.Equal(kind, FileKinds.Detect(content));
    }

    [Fact]
    public void Plain_zip_executable_and_text_are_rejected()
    {
        using var zip = Package("readme.txt");
        using var exe = new MemoryStream("MZ\x90\0"u8.ToArray());
        using var text = new MemoryStream(Encoding.UTF8.GetBytes("%PD not quite"));
        using var empty = new MemoryStream();

        Assert.Null(FileKinds.Detect(zip));
        Assert.Null(FileKinds.Detect(exe));
        Assert.Null(FileKinds.Detect(text));
        Assert.Null(FileKinds.Detect(empty));
    }

    private static MemoryStream Package(params string[] parts)
    {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var part in parts)
            {
                using var writer = new StreamWriter(zip.CreateEntry(part).Open());
                writer.Write("<x/>");
            }
        }

        stream.Position = 0;
        return stream;
    }
}
