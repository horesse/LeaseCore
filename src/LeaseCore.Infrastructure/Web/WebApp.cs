using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;

namespace LeaseCore.Infrastructure.Web;

/// <summary>
/// Serves a built SPA (src/clients/web/dist for the API, src/clients/platform/dist for the platform) from
/// <c>Web:Root</c> when it is configured: the e2e tests and a single-host deployment. In development Vite serves it
/// instead and proxies <c>/api</c> here. These are middlewares, not endpoints: the HTML shell and its assets are public,
/// the API behind them is not.
/// </summary>
public static class WebApp
{
    /// <summary>OIDC client of the back-office SPA in the realm <c>leasecore</c> (deploy/keycloak).</summary>
    public const string LeaseCoreClientId = "leasecore-web";

    /// <summary>OIDC client of the platform's admin SPA in the realm <c>platform</c> (deploy/keycloak).</summary>
    public const string PlatformClientId = "platform-web";

    /// <param name="clientId">The SPA's OIDC client, which its <c>/config.json</c> names.</param>
    public static WebApplication UseWebApp(this WebApplication app, string clientId)
    {
        ArgumentNullException.ThrowIfNull(app);
        var root = app.Configuration["Web:Root"];
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
        {
            return app;
        }

        var files = new PhysicalFileProvider(Path.GetFullPath(root));

        // Runtime settings of the frontend: the same build runs against any Keycloak.
        var authority = app.Configuration["Web:Authority"] ?? app.Configuration["Auth:Authority"];
        app.MapWhen(
            http => HttpMethods.IsGet(http.Request.Method) && http.Request.Path == "/config.json",
            config => config.Run(http => http.Response.WriteAsJsonAsync(new { authority, clientId })));

        // Client-side routes (/catalog/asset-types/5) get the HTML shell; /api and real files pass through.
        app.Use((http, next) =>
        {
            var path = http.Request.Path;
            if (HttpMethods.IsGet(http.Request.Method)
                && !path.StartsWithSegments("/api")
                && !path.StartsWithSegments("/health")
                && !path.StartsWithSegments("/alive")
                && !path.StartsWithSegments("/openapi")
                && !path.StartsWithSegments("/scalar")
                && !Path.HasExtension(path.Value))
            {
                http.Request.Path = "/index.html";
            }

            return next(http);
        });

        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = files,

            // index.html must never be cached, the hashed assets forever.
            OnPrepareResponse = context => context.Context.Response.Headers.CacheControl =
                context.File.Name == "index.html" ? "no-cache" : "public, max-age=31536000, immutable",
        });

        return app;
    }
}
