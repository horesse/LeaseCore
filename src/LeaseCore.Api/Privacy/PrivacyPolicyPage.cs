using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Api.Privacy;

/// <summary>Public document served alongside the SPA shell, using only the explicitly published settings.</summary>
internal static partial class PrivacyPolicyPage
{
    private static readonly string Template = ReadTemplate();
    private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");

    public static void UsePrivacyPolicyPage(this WebApplication app) => app.MapWhen(
        http => http.Request.Path == "/privacy.html" && (HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method)),
        page => page.Run(ServeAsync));

    private static async Task ServeAsync(HttpContext http)
    {
        http.Response.ContentType = "text/html; charset=utf-8";
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'; base-uri 'none'";
        if (HttpMethods.IsHead(http.Request.Method))
        {
            return;
        }

        var db = http.RequestServices.GetRequiredService<PartiesDbContext>();
        var published = await db.PrivacyPolicy.AsNoTracking().Select(p => p.Published).SingleAsync(http.RequestAborted);
        await http.Response.WriteAsync(published is null ? Template : Render(published), http.RequestAborted);
    }

    private static string Render(PrivacyPolicyContent published) => PolicyField().Replace(Template, match =>
        WebUtility.HtmlEncode(match.Groups["field"].Value switch
        {
            "edition" => $"Редакция {published.Edition} · действует с {published.EffectiveOn?.ToString("d MMMM yyyy 'г.'", Russian)}",
            "notice" => "",
            "operator-name" => published.OperatorName,
            "operator-address" => published.OperatorAddress,
            "operator-contact" => published.OperatorContact,
            "legal-bases" => published.LegalBases,
            "retention" => published.Retention,
            "recipients" => published.Recipients,
            "transfers" => published.Transfers,
            _ => throw new InvalidOperationException("Unknown privacy policy field in the HTML template."),
        }));

    private static string ReadTemplate()
    {
        using var stream = typeof(PrivacyPolicyPage).Assembly.GetManifestResourceStream("LeaseCore.PrivacyPolicy.html")
            ?? throw new InvalidOperationException("The privacy policy HTML template is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [GeneratedRegex("<!--policy:(?<field>[a-z-]+)-->.*?<!--/policy:\\k<field>-->", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex PolicyField();
}
