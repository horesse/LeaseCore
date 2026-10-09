using LeaseCore.Infrastructure.Security;
using LeaseCore.Infrastructure.Web;
using Microsoft.AspNetCore.Authorization;
using Microsoft.OpenApi;
using Scalar.AspNetCore;

namespace LeaseCore.Api;

/// <summary>
/// OpenAPI document and the Scalar reference at <c>/scalar</c>: a developer tool, mapped only when
/// <c>OpenApi:Enabled</c> is true (the AppHost and the http launch profile set it). The document itself is always
/// built: the SPA's client is generated from its committed copy (src/clients/web/openapi.json), which
/// <c>OpenApiDocumentTests</c> keeps in sync. The page signs in against the
/// same Keycloak realm with Authorization Code + PKCE, so "Try it" calls run with the user's roles and unit.
/// Off by default: with it on, the document and the page are anonymous, which the endpoint policy rule allows
/// only for health checks.
/// </summary>
public static class ApiReference
{
    /// <summary>Public OIDC client of the Scalar page in the Keycloak realm (deploy/keycloak).</summary>
    public const string ClientId = "leasecore-scalar";

    private const string SchemeName = "Keycloak";

    public static bool IsEnabled(IConfiguration configuration) => configuration.GetValue("OpenApi:Enabled", false);

    public static IHostApplicationBuilder AddApiReference(this IHostApplicationBuilder builder)
    {
        var authority = builder.Configuration["Auth:Authority"]!.TrimEnd('/');

        builder.Services.AddOpenApi(options =>
        {
            options.UseLeaseCoreContract();
            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Info.Title = "LeaseCore API";
                document.Components ??= new OpenApiComponents();
                document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
                document.Components.SecuritySchemes[SchemeName] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.OAuth2,
                    Description = "Keycloak, realm leasecore.",
                    Flows = new OpenApiOAuthFlows
                    {
                        AuthorizationCode = new OpenApiOAuthFlow
                        {
                            AuthorizationUrl = new Uri($"{authority}/protocol/openid-connect/auth"),
                            TokenUrl = new Uri($"{authority}/protocol/openid-connect/token"),
                            // organization:* puts the caller's Keycloak organizations, the tenants, in the token (docs/multitenancy.md).
                            Scopes = new Dictionary<string, string> { ["openid"] = "OpenID Connect", ["organization:*"] = "Компании пользователя" },
                        },
                    },
                };
                return Task.CompletedTask;
            });

            // Every API endpoint has a policy (EndpointPolicyTests); mark those so Scalar sends the token.
            options.AddOperationTransformer((operation, context, _) =>
            {
                if (context.Description.ActionDescriptor.EndpointMetadata.OfType<IAuthorizeData>().Any())
                {
                    operation.Security ??= [];
                    operation.Security.Add(new OpenApiSecurityRequirement
                    {
                        [new OpenApiSecuritySchemeReference(SchemeName, context.Document)] = [],
                    });
                }

                return Task.CompletedTask;
            });
        });

        return builder;
    }

    public static WebApplication MapApiReference(this WebApplication app)
    {
        if (!IsEnabled(app.Configuration))
        {
            return app;
        }

        app.MapOpenApi().AllowAnonymous();
        // Keycloak returns to the page itself (the realm allows /scalar/* on the API's origin); Scalar leaves the
        // redirect URI empty unless it is given. The AI agent and telemetry would send the document to scalar.com.
        app.MapScalarApiReference((options, http) => options
            .WithTitle("LeaseCore API")
            .DisableAgent()
            .DisableTelemetry()
            .AddPreferredSecuritySchemes(SchemeName)
            .AddAuthorizationCodeFlow(SchemeName, flow => flow
                .WithClientId(ClientId)
                .WithPkce(Pkce.Sha256)
                .WithRedirectUri($"{http.Request.Scheme}://{http.Request.Host}{http.Request.PathBase}/scalar/")
                .WithSelectedScopes(["openid", "organization:*"]))
            .EnablePersistentAuthentication())
            .AllowAnonymous();

        return app;
    }
}
