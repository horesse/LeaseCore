using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace LeaseCore.Platform.Api.Security;

/// <summary>The roles of the realm <c>platform</c> (deploy/keycloak/platform-realm.json): the rights of the platform's administrators come from the token, without OpenFGA.</summary>
public static class PlatformRoles
{
    /// <summary>Владелец платформы: everything.</summary>
    public const string Owner = "platform-owner";

    /// <summary>Менеджер арендаторов: creates companies, changes their plan, functions and status.</summary>
    public const string TenantManager = "tenant-manager";

    /// <summary>Инженер поддержки: reads everything, repeats a failed preparation.</summary>
    public const string Support = "support-engineer";

    /// <summary>Финансы: plans, prices and bought functions.</summary>
    public const string Finance = "finance";

    public static IReadOnlyList<string> All { get; } = [Owner, TenantManager, Support, Finance];
}

/// <summary>The policies of the platform's endpoints; every endpoint requires one.</summary>
public static class PlatformPolicies
{
    /// <summary>Any administrator of the platform: reads.</summary>
    public const string Read = nameof(Read);

    /// <summary>Creates companies and moves their status.</summary>
    public const string ManageTenants = nameof(ManageTenants);

    /// <summary>Deletes a closed company's data before its keeping ends (docs/platform.md, «Удаление компании»): it cannot be undone.</summary>
    public const string DeleteTenants = nameof(DeleteTenants);

    /// <summary>Repeats a failed step of the preparation.</summary>
    public const string Provisioning = nameof(Provisioning);

    /// <summary>Changes a company's plan and its functions.</summary>
    public const string Subscriptions = nameof(Subscriptions);

    /// <summary>Edits the plans.</summary>
    public const string ManagePlans = nameof(ManagePlans);

    /// <summary>Registers the database clusters and moves companies between them (docs/operations.md).</summary>
    public const string ManageClusters = nameof(ManageClusters);

    public static IReadOnlyDictionary<string, string[]> Roles { get; } = new Dictionary<string, string[]>
    {
        [Read] = [.. PlatformRoles.All],
        [ManageTenants] = [PlatformRoles.Owner, PlatformRoles.TenantManager],
        [DeleteTenants] = [PlatformRoles.Owner],
        [Provisioning] = [PlatformRoles.Owner, PlatformRoles.TenantManager, PlatformRoles.Support],
        [Subscriptions] = [PlatformRoles.Owner, PlatformRoles.TenantManager, PlatformRoles.Finance],
        [ManagePlans] = [PlatformRoles.Owner, PlatformRoles.Finance],
        [ManageClusters] = [PlatformRoles.Owner, PlatformRoles.Support],
    };
}

public static class PlatformSecurity
{
    /// <summary>The audience the realm <c>platform</c> adds to the tokens of the admin app.</summary>
    public const string Audience = "leasecore-platform-api";

    /// <summary>JWT bearer against the realm <c>platform</c> (<c>Auth:Authority</c>) and a policy per <see cref="PlatformPolicies"/>.</summary>
    public static IHostApplicationBuilder AddPlatformSecurity(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var authority = builder.Configuration["Auth:Authority"]
            ?? throw new InvalidOperationException("Auth:Authority (the realm platform) is not configured.");
        builder.Services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.Authority = authority;
                options.Audience = Audience;
                options.RequireHttpsMetadata = builder.Configuration.GetValue("Auth:RequireHttpsMetadata", !builder.Environment.IsDevelopment());
                options.MapInboundClaims = false;
                options.TokenValidationParameters.NameClaimType = "preferred_username";
                options.TokenValidationParameters.RoleClaimType = "roles";
            });

        var authorization = builder.Services.AddAuthorizationBuilder();
        foreach (var (policy, roles) in PlatformPolicies.Roles)
        {
            authorization.AddPolicy(policy, p => p.RequireAuthenticatedUser().RequireRole(roles));
        }

        return builder;
    }

    /// <summary>Who did it, for the journal: the administrator's login.</summary>
    public static string Actor(this HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        return http.User.Identity?.Name ?? http.User.FindFirst("sub")?.Value ?? "unknown";
    }
}
