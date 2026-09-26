using LeaseCore.SharedKernel.Errors;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;

namespace LeaseCore.Infrastructure.Files;

/// <summary>
/// One uploaded file, spooled to a temporary file while it streams in, so neither the request nor the file is ever
/// held in memory whole. Its <see cref="Kind"/> is detected from the content. Disposing deletes the temporary file.
/// </summary>
public sealed class FileUpload : IAsyncDisposable
{
    private readonly string _path;

    private FileUpload(string path, string name, long size, FileKind kind)
    {
        _path = path;
        Name = name;
        Size = size;
        Kind = kind;
    }

    public string Name { get; }

    public long Size { get; }

    public FileKind Kind { get; }

    public Stream OpenRead() => new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous);

    /// <summary>
    /// Reads the first file of a <c>multipart/form-data</c> request (CMN-2: an upload is a request of its own).
    /// A file over <paramref name="maxBytes"/> is cut off as soon as it crosses the limit; a file of another type
    /// than <see cref="FileKinds.AllowedList"/> is rejected by its signature.
    /// </summary>
    public static async Task<FileUpload> ReadAsync(HttpRequest request, long maxBytes, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var mediaType)
            || !mediaType.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase)
            || HeaderUtilities.RemoveQuotes(mediaType.Boundary).Value is not { Length: > 0 } boundary)
        {
            throw new DomainException("Файл отправляется формой multipart/form-data.");
        }

        var reader = new MultipartReader(boundary, request.Body);
        while (await reader.ReadNextSectionAsync(ct) is { } section)
        {
            if (!ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var disposition)
                || !disposition.DispositionType.Equals("form-data")
                || HeaderUtilities.RemoveQuotes(disposition.FileNameStar.HasValue ? disposition.FileNameStar : disposition.FileName).Value is not { Length: > 0 } fileName)
            {
                continue;
            }

            var path = Path.GetTempFileName();
            try
            {
                var size = await CopyAsync(section.Body, path, maxBytes, ct);
                if (size == 0)
                {
                    throw new DomainException("Файл пустой.");
                }

                await using var stored = new FileStream(path, FileMode.Open, FileAccess.Read);
                var kind = FileKinds.Detect(stored)
                    ?? throw new DomainException($"Такой тип файла не принимается. Можно загрузить: {FileKinds.AllowedList}.");
                return new FileUpload(path, Path.GetFileName(fileName.Trim()), size, kind);
            }
            catch
            {
                File.Delete(path);
                throw;
            }
        }

        throw new DomainException("В запросе нет файла.");
    }

    public ValueTask DisposeAsync()
    {
        File.Delete(_path);
        return ValueTask.CompletedTask;
    }

    private static async Task<long> CopyAsync(Stream source, string path, long maxBytes, CancellationToken ct)
    {
        await using var target = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous);
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, ct)) > 0)
        {
            total += read;
            if (total > maxBytes)
            {
                throw new DomainException($"Файл больше {FileLimits.Megabytes(maxBytes)}.");
            }

            await target.WriteAsync(buffer.AsMemory(0, read), ct);
        }

        return total;
    }
}
