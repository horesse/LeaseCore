using System.Reflection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;

namespace LeaseCore.Infrastructure.Web;

/// <summary>
/// The SPA's runtime settings and, when <c>Web:Root</c> is configured (the e2e tests, a single-host deployment), the
/// built SPA itself (src/clients/web/dist). <c>/config.json</c>
/// is always answered here: the SPA's build carries no address of Keycloak, Vite in development and the YARP container
/// of a stand proxy the file to this process, so one image works on any stand. These are middlewares, not endpoints:
/// the HTML shell, its assets and its settings are public, the API behind them is not.
/// </summary>
public static class WebApp
{
    /// <summary>OIDC client of the back-office SPA in the realm <c>leasecore</c> (deploy/keycloak).</summary>
    public const string LeaseCoreClientId = "leasecore-web";


    /// <param name="clientId">The SPA's OIDC client, which its <c>/config.json</c> names.</param>
    public static WebApplication UseWebApp(this WebApplication app, string clientId)
    {
        ArgumentNullException.ThrowIfNull(app);

        // Runtime settings of the frontend: the same build runs against any Keycloak. Web:Authority is the address the
        // browser reaches Keycloak at, when it differs from the one this process fetches the keys from (Auth:Authority):
        // https://auth.leasecore.by in the chart, http://localhost:8080 on the compose stand.
        var authority = app.Configuration["Web:Authority"] ?? app.Configuration["Auth:Authority"];
        var build = typeof(WebApp).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var version = build?.Split('+', 2)[0] ?? "unknown";
        var winterThemeEnabled = bool.TryParse(app.Configuration["Web:WinterThemeEnabled"], out var enabled) && enabled;
        app.MapWhen(
            http => HttpMethods.IsGet(http.Request.Method) && http.Request.Path == "/config.json",
            config => config.Run(http =>
            {
                http.Response.Headers.CacheControl = "no-store";
                return http.Response.WriteAsJsonAsync(new { authority, clientId, version, winterThemeEnabled });
            }));

        var root = app.Configuration["Web:Root"];
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
        {
            return app;
        }

        var files = new PhysicalFileProvider(Path.GetFullPath(root));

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
