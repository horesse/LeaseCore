using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Serialization;

namespace LeaseCore.Platform.Api.Provisioning;

/// <summary>
/// The organizations of the companies in the Keycloak realm of LeaseCore (docs/multitenancy.md): the alias is the
/// company's code, the domain <c>&lt;code&gt;.&lt;Platform:TenantDomain&gt;</c>. The platform's confidential client
/// <c>leasecore-platform</c> of that realm (<c>Platform:Keycloak:Authority</c>, <c>:ClientId</c>, <c>:ClientSecret</c>)
/// has <c>manage-realm</c>, which Keycloak asks for organizations.
/// </summary>
public sealed class KeycloakOrganizations(HttpClient http, IConfiguration configuration)
{
    /// <summary>Creates the organization, or leaves the one that exists.</summary>
    public async Task EnsureAsync(string alias, string name, CancellationToken ct)
    {
        if (await FindAsync(alias, ct) is not null)
        {
            return;
        }

        var domain = configuration["Platform:TenantDomain"] ?? "leasecore.by";
        using var create = await RequestAsync(HttpMethod.Post, "organizations", ct);
        create.Content = JsonContent.Create(new
        {
            name,
            alias,
            enabled = true,
            domains = new[] { new { name = $"{alias}.{domain}", verified = false } },
        });
        using var created = await http.SendAsync(create, ct);
        if (created.StatusCode != HttpStatusCode.Conflict)
        {
            await EnsureSuccessAsync(created, ct);
        }
    }

    /// <summary>
    /// Deletes the company's organization and its people (docs/platform.md, «Удаление компании»): an account that belongs
    /// to this organization only is deleted, one that is a member of another company too leaves this one. Nothing to
    /// delete is not an error. The platform's client needs <c>manage-users</c> of the realm.
    /// </summary>
    /// <returns>How many accounts were deleted.</returns>
    public async Task<int> DeleteAsync(string alias, CancellationToken ct)
    {
        if (await FindAsync(alias, ct) is not { } organization)
        {
            return 0;
        }

        var deleted = 0;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        while (true)
        {
            using var page = await RequestAsync(HttpMethod.Get, $"organizations/{organization.Id}/members?first=0&max=100&briefRepresentation=true", ct);
            using var listed = await http.SendAsync(page, ct);
            await EnsureSuccessAsync(listed, ct);
            // A member removed is gone from the next page; one listed again would loop.
            var members = (await listed.Content.ReadFromJsonAsync<List<MemberRepresentation>>(ct) ?? []).Where(m => seen.Add(m.Id)).ToList();
            if (members.Count == 0)
            {
                break;
            }

            foreach (var member in members)
            {
                using var of = await RequestAsync(HttpMethod.Get, $"organizations/members/{member.Id}/organizations?briefRepresentation=true", ct);
                using var memberships = await http.SendAsync(of, ct);
                await EnsureSuccessAsync(memberships, ct);
                var others = (await memberships.Content.ReadFromJsonAsync<List<OrganizationRepresentation>>(ct) ?? []).Count(o => o.Id != organization.Id);
                using var remove = others == 0
                    ? await RequestAsync(HttpMethod.Delete, $"users/{member.Id}", ct)
                    : await RequestAsync(HttpMethod.Delete, $"organizations/{organization.Id}/members/{member.Id}", ct);
                using var removed = await http.SendAsync(remove, ct);
                if (removed.StatusCode == HttpStatusCode.Forbidden)
                {
                    throw new InvalidOperationException("Клиенту leasecore-platform в realm LeaseCore нужна роль manage-users, чтобы удалить учётные записи компании.");
                }

                if (removed.StatusCode != HttpStatusCode.NotFound)
                {
                    await EnsureSuccessAsync(removed, ct);
                }

                deleted += others == 0 ? 1 : 0;
            }
        }

        using var delete = await RequestAsync(HttpMethod.Delete, $"organizations/{organization.Id}", ct);
        using var done = await http.SendAsync(delete, ct);
        if (done.StatusCode != HttpStatusCode.NotFound)
        {
            await EnsureSuccessAsync(done, ct);
        }

        return deleted;
    }

    private async Task<OrganizationRepresentation?> FindAsync(string alias, CancellationToken ct)
    {
        using var list = await RequestAsync(HttpMethod.Get, $"organizations?search={Uri.EscapeDataString(alias)}&briefRepresentation=true&max=100", ct);
        using var listed = await http.SendAsync(list, ct);
        await EnsureSuccessAsync(listed, ct);
        return (await listed.Content.ReadFromJsonAsync<List<OrganizationRepresentation>>(ct) ?? []).FirstOrDefault(o => o.Alias == alias);
    }

    private async Task<HttpRequestMessage> RequestAsync(HttpMethod method, string path, CancellationToken ct)
    {
        var authority = configuration["Platform:Keycloak:Authority"]?.TrimEnd('/')
            ?? throw new InvalidOperationException("Platform:Keycloak:Authority (the LeaseCore realm) is not configured.");
        var secret = configuration["Platform:Keycloak:ClientSecret"]
            ?? throw new InvalidOperationException("Platform:Keycloak:ClientSecret is not configured.");
        using var token = await http.PostAsync(
            new Uri($"{authority}/protocol/openid-connect/token"),
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = configuration["Platform:Keycloak:ClientId"] ?? "leasecore-platform",
                ["client_secret"] = secret,
            }),
            ct);
        await EnsureSuccessAsync(token, ct);
        var accessToken = (await token.Content.ReadFromJsonAsync<TokenResponse>(ct))?.AccessToken
            ?? throw new InvalidOperationException("Keycloak returned no access token for the platform's client.");

        // https://host/realms/leasecore → https://host/admin/realms/leasecore
        var admin = authority.Replace("/realms/", "/admin/realms/", StringComparison.Ordinal);
        var request = new HttpRequestMessage(method, new Uri($"{admin}/{path}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return request;
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            throw new HttpRequestException($"Keycloak answered {(int)response.StatusCode}: {body}", null, response.StatusCode);
        }
    }

    private sealed record TokenResponse([property: JsonPropertyName("access_token")] string AccessToken);

    private sealed record OrganizationRepresentation(string Id, string Alias);

    private sealed record MemberRepresentation(string Id);
}
