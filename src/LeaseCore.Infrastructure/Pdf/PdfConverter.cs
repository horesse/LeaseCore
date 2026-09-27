using System.Net.Http.Headers;
using LeaseCore.SharedKernel.Errors;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LeaseCore.Infrastructure.Pdf;

/// <summary>DOC-4: a Word document converted to PDF.</summary>
public interface IPdfConverter
{
    Task<byte[]> ConvertDocxAsync(byte[] docx, string fileName, CancellationToken ct);
}

/// <summary>
/// DOC-4 through Gotenberg (LibreOffice behind an HTTP API, the <c>gotenberg</c> resource in the AppHost): the printed
/// document is laid out by the same engine that opens docx files, so a template prints as the user designed it. No
/// PDF library re-implements Word layout well enough, and LibreOffice in the API's own image would make every API
/// instance a gigabyte heavier. The address is <c>ConnectionStrings:gotenberg</c>.
/// </summary>
internal sealed class GotenbergPdfConverter(HttpClient http, ILogger<GotenbergPdfConverter> logger) : IPdfConverter
{
    public async Task<byte[]> ConvertDocxAsync(byte[] docx, string fileName, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(docx);
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(docx);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.openxmlformats-officedocument.wordprocessingml.document");

        // Gotenberg picks the converter by the extension; the name itself is not used.
        form.Add(file, "files", "document.docx");
        try
        {
            using var response = await http.PostAsync(new Uri("forms/libreoffice/convert", UriKind.Relative), form, ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogError("PDF conversion of {File} failed: {Status} {Body}", fileName, response.StatusCode, await response.Content.ReadAsStringAsync(ct));
                throw new PdfUnavailableException();
            }

            return await response.Content.ReadAsByteArrayAsync(ct);
        }
        catch (HttpRequestException e)
        {
            logger.LogError(e, "PDF conversion of {File} failed: the converter is unreachable", fileName);
            throw new PdfUnavailableException();
        }
    }
}

/// <summary>The converter did not answer: the docx is still there to download.</summary>
public sealed class PdfUnavailableException() : DomainException("PDF сейчас не сформировать: сервис конвертации недоступен. Скачайте документ в DOCX.");

public static class PdfConverterRegistration
{
    public static IHostApplicationBuilder AddPdfConverter(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (builder.Services.Any(s => s.ServiceType == typeof(IPdfConverter)))
        {
            return builder;
        }

        builder.Services.AddHttpClient<IPdfConverter, GotenbergPdfConverter>(client =>
        {
            var address = builder.Configuration.GetConnectionString("gotenberg") ?? "http://localhost:3000";
            client.BaseAddress = new Uri(address.EndsWith('/') ? address : address + "/");
            client.Timeout = TimeSpan.FromSeconds(60);
        });
        return builder;
    }
}
