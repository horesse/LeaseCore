using LeaseCore.SharedKernel.Masking;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.DependencyInjection;

namespace LeaseCore.Infrastructure.Auditing;

/// <summary>
/// Design A2, A10: a sign-in is the first request of a Keycloak session (the <c>sid</c> of its tokens) the API sees. It is
/// written to the journal once per session with the address and the browser; the sessions already seen are cached.
/// </summary>
public static class SignIns
{
    private static readonly HybridCacheEntryOptions Seen = new() { Expiration = TimeSpan.FromHours(12), LocalCacheExpiration = TimeSpan.FromHours(12) };

    public static async Task TrackAsync(HttpContext http, string subject, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(http);
        if (http.User.FindFirst("sid")?.Value is not { Length: > 0 } session)
        {
            return;
        }

        var cache = http.RequestServices.GetRequiredService<HybridCache>();
        await cache.GetOrCreateAsync(
            $"signin:{session}",
            (Http: http, Subject: subject, Session: session),
            static async (state, token) =>
            {
                var journal = state.Http.RequestServices.GetRequiredService<AccountJournal>();
                var login = state.Http.User.FindFirst("preferred_username")?.Value;
                await journal.RecordAsync(
                    AccountJournal.SignIn,
                    state.Subject,
                    [
                        new AuditChange("Login", null, login),
                        new AuditChange("Browser", null, Browser(state.Http.Request.Headers.UserAgent.ToString())),
                        new AuditChange("Session", null, state.Session, MaskMode.Full),
                    ],
                    token);
                return true;
            },
            Seen,
            cancellationToken: ct);
    }

    /// <summary>«Chrome · Windows» from a User-Agent; what a person recognizes, not every version.</summary>
    public static string Browser(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent))
        {
            return "Неизвестный браузер";
        }

        var browser = userAgent switch
        {
            _ when userAgent.Contains("Edg/", StringComparison.Ordinal) => "Edge",
            _ when userAgent.Contains("OPR/", StringComparison.Ordinal) || userAgent.Contains("Opera", StringComparison.Ordinal) => "Opera",
            _ when userAgent.Contains("YaBrowser", StringComparison.Ordinal) => "Яндекс Браузер",
            _ when userAgent.Contains("Firefox/", StringComparison.Ordinal) => "Firefox",
            _ when userAgent.Contains("Chrome/", StringComparison.Ordinal) || userAgent.Contains("Chromium", StringComparison.Ordinal) => "Chrome",
            _ when userAgent.Contains("Safari/", StringComparison.Ordinal) => "Safari",
            _ => "Браузер",
        };
        var system = userAgent switch
        {
            _ when userAgent.Contains("Windows", StringComparison.Ordinal) => "Windows",
            _ when userAgent.Contains("Android", StringComparison.Ordinal) => "Android",
            _ when userAgent.Contains("iPhone", StringComparison.Ordinal) || userAgent.Contains("iPad", StringComparison.Ordinal) => "iOS",
            _ when userAgent.Contains("Mac OS", StringComparison.Ordinal) => "macOS",
            _ when userAgent.Contains("Linux", StringComparison.Ordinal) => "Linux",
            _ => null,
        };
        return system is null ? browser : $"{browser} · {system}";
    }
}
