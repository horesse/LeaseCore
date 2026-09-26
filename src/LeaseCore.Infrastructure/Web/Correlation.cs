using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace LeaseCore.Infrastructure.Web;

/// <summary>
/// CMN-3: the correlation id is the W3C trace id. Messages a request sends carry it on (Wolverine propagates the
/// trace), so the audit journal groups a request with what it caused, and the client gets it in <see cref="Header"/>.
/// </summary>
public static class Correlation
{
    public const string Header = "X-Correlation-Id";

    public static string? Current(HttpContext? http) => Activity.Current?.TraceId.ToString() ?? http?.TraceIdentifier;

    /// <summary>Returns the correlation id on every answer, so a user can quote it and the journal can find it.</summary>
    public static IApplicationBuilder UseCorrelationId(this IApplicationBuilder app) => app.Use((context, next) =>
    {
        context.Response.OnStarting(() =>
        {
            if (Current(context) is { } id)
            {
                context.Response.Headers[Header] = id;
            }

            return Task.CompletedTask;
        });
        return next(context);
    });
}
