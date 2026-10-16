using System.Globalization;
using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace LeaseCore.Parties.Egr;

/// <summary>
/// An organization or an entrepreneur as the Unified State Register of legal entities and entrepreneurs (ЕГР) knows it
/// (design P7, «Заполнить из ЕГР»). Fields the register does not give stay empty.
/// </summary>
/// <param name="Entrepreneur">An entrepreneur: <see cref="FullName"/> is the person's full name.</param>
/// <param name="Status">«Действующий», «Ликвидирован»…</param>
/// <param name="LegalForm">The legal form as the register names it, «Общество с ограниченной ответственностью».</param>
/// <param name="Activity">The main activity, «46690 · Оптовая торговля машинами».</param>
public sealed record EgrRecord(
    string Unp,
    bool Entrepreneur,
    string? Status,
    string FullName,
    string? ShortName,
    string? LegalForm,
    DateOnly? RegisteredOn,
    string? Registrar,
    string? PostalCode,
    string? City,
    string? AddressLine,
    string? Activity);

/// <summary>The state register (ЕГР); a lookup is by UNP.</summary>
public interface IEgrRegistry
{
    /// <summary>The record, or <c>null</c> when the register has no such UNP.</summary>
    /// <exception cref="EgrUnavailableException">The register did not answer.</exception>
    Task<EgrRecord?> FindAsync(string unp, CancellationToken ct);
}

public sealed class EgrUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Section <c>Parties:Egr</c>: where the register's public API is.</summary>
public sealed class EgrOptions
{
    public const string Section = "Parties:Egr";

    public Uri BaseUrl { get; set; } = new("https://egr.gov.by/api/v2/egr/");
}

/// <summary>
/// The public JSON API of egr.gov.by: base data, names, address and activity are separate calls by registration number
/// (the UNP). Its answers are arrays of versions with nested reference objects, so the parser looks fields up by name at
/// any depth and takes the current version (no end date).
/// </summary>
internal sealed class HttpEgrRegistry(HttpClient http, ILogger<HttpEgrRegistry> logger) : IEgrRegistry
{
    public async Task<EgrRecord?> FindAsync(string unp, CancellationToken ct)
    {
        var baseInfo = await GetAsync($"getBaseInfoByRegNum/{unp}", ct);
        if (baseInfo is null)
        {
            return null;
        }

        // An organization has names; an entrepreneur has the person's full name instead.
        var names = await GetAsync($"getJurNamesByRegNum/{unp}", ct);
        var entrepreneur = names is null && await GetAsync($"getIPFIOByRegNum/{unp}", ct) is { } fio ? Text(fio, "vfio") : null;
        var address = await GetAsync($"getAddressByRegNum/{unp}", ct);
        var activity = await GetAsync($"getVEDByRegNum/{unp}", ct);

        var fullName = entrepreneur ?? (names is { } n ? Text(n, "vfn", "vn", "vnm") : null);
        if (fullName is null)
        {
            return null;
        }

        var street = address is { } a
            ? string.Join(", ", new[] { Text(a, "vulitsa", "vstreet"), Text(a, "vdom") is { } dom ? $"д. {dom}" : null, Text(a, "vpom") is { } pom ? $"пом. {pom}" : null }
                .Where(s => !string.IsNullOrWhiteSpace(s)))
            : null;
        var code = activity is { } v ? Text(v, "vkvdn", "nkvdn") : null;
        var activityName = activity is { } w ? Text(w, "vnvdnp", "vnvdn") : null;
        return new EgrRecord(
            unp,
            entrepreneur is not null,
            Text(baseInfo.Value, "vnsostk", "vnsost"),
            fullName,
            names is { } s ? Text(s, "vnm", "vn") : null,
            names is { } f ? Text(f, "vnopfp", "vnopf") : null,
            Text(baseInfo.Value, "dfrom") is { } from && DateTimeOffset.TryParse(from, CultureInfo.InvariantCulture, out var registered)
                ? DateOnly.FromDateTime(registered.Date)
                : null,
            Text(baseInfo.Value, "vnuzp", "vnorg", "vnanp"),
            address is { } p ? Text(p, "nindex", "vindex") : null,
            address is { } c ? Text(c, "vnp", "vgorod") : null,
            string.IsNullOrWhiteSpace(street) ? null : street,
            code is null ? activityName : activityName is null ? code : $"{code} · {activityName}");
    }

    /// <summary>The current version of a call's answer; <c>null</c> when the register has nothing for the UNP.</summary>
    private async Task<JsonElement?> GetAsync(string path, CancellationToken ct)
    {
        try
        {
            using var response = await http.GetAsync(new Uri(path, UriKind.Relative), ct);
            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.NoContent)
            {
                return null;
            }

            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Array)
            {
                return root.ValueKind == JsonValueKind.Object ? root.Clone() : null;
            }

            var versions = root.EnumerateArray().ToList();
            var current = versions.FirstOrDefault(e => Find(e, "dto") is not { ValueKind: not JsonValueKind.Null });
            return versions.Count == 0 ? null : (current.ValueKind == JsonValueKind.Undefined ? versions[^1] : current).Clone();
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            PartiesLog.EgrUnavailable(logger, e);
            throw new EgrUnavailableException("ЕГР не отвечает, заполните данные вручную.", e);
        }
    }

    private static string? Text(JsonElement element, params string[] names)
    {
        foreach (var name in names)
        {
            if (Find(element, name) is { } found && found.ValueKind is JsonValueKind.String or JsonValueKind.Number)
            {
                var text = found.ToString().Trim();
                if (text.Length > 0)
                {
                    return text;
                }
            }
        }

        return null;
    }

    /// <summary>A property by name at any depth, the shallowest first.</summary>
    private static JsonElement? Find(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        foreach (var property in element.EnumerateObject())
        {
            if (property.NameEquals(name))
            {
                return property.Value;
            }
        }

        foreach (var property in element.EnumerateObject())
        {
            if (Find(property.Value, name) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }
}
