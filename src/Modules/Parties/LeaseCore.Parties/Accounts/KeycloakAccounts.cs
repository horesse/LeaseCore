using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.SharedKernel.Errors;
using Microsoft.Extensions.Configuration;

namespace LeaseCore.Parties.Accounts;

/// <summary>A Keycloak user as the employee card needs it; <see cref="Subject"/> is the user id, the <c>sub</c> of its tokens.</summary>
public sealed record Account(string Subject, string Login, string? Email, string? FirstName, string? LastName, bool Enabled);

/// <summary>A new account: the user signs in with <see cref="TemporaryPassword"/> once and sets their own.</summary>
public sealed record NewAccount(string Login, string? Email, string? FirstName, string? LastName, IReadOnlyCollection<string> Roles);

public sealed record CreatedAccount(Account Account, string TemporaryPassword);

/// <summary>The employee accounts in Keycloak (вне ТЗ): an employee is bound to an account that exists, or to one created for them.</summary>
public interface IAccountDirectory
{
    Task<Account?> FindAsync(string subject, CancellationToken ct);

    Task<Account?> FindByLoginAsync(string login, CancellationToken ct);

    Task<CreatedAccount> CreateAsync(NewAccount account, CancellationToken ct);

    Task DeleteAsync(string subject, CancellationToken ct);

    /// <summary>
    /// Makes the account a member of the current company's organization in Keycloak, so its tokens carry the company and
    /// the API admits it (docs/multitenancy.md); a member already stays one.
    /// </summary>
    Task JoinCompanyAsync(string subject, CancellationToken ct);

    /// <summary>
    /// Sends Keycloak's letter with a link to set a password (valid for <paramref name="lifespan"/>): the platform's
    /// invitation of a company's first administrator.
    /// </summary>
    Task InviteAsync(string subject, TimeSpan lifespan, CancellationToken ct);
}

/// <summary>
/// Keycloak Admin REST API with the confidential client <c>leasecore-api-admin</c> (client credentials; its service account
/// has <c>realm-management</c> view-users, query-users, manage-users, view-realm and manage-realm, which Keycloak asks for
/// organization members, see deploy/keycloak). The realm and the token endpoint come from <c>Auth:Authority</c>, the secret
/// from <c>Auth:Admin:ClientSecret</c>; the organization is the current tenant's (its alias is the tenant's id).
/// </summary>
internal sealed class KeycloakAccounts(HttpClient http, IConfiguration configuration, CurrentTenant tenant) : IAccountDirectory
{
    // No 0/O, 1/l/I: the administrator dictates the password to the employee.
    private const string PasswordAlphabet = "abcdefghijkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public async Task<Account?> FindAsync(string subject, CancellationToken ct)
    {
        using var request = await RequestAsync(HttpMethod.Get, $"users/{Uri.EscapeDataString(subject)}", ct);
        using var response = await http.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureSuccessAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<UserRepresentation>(ct))?.ToAccount();
    }

    public async Task<Account?> FindByLoginAsync(string login, CancellationToken ct)
    {
        using var request = await RequestAsync(HttpMethod.Get, $"users?exact=true&briefRepresentation=true&username={Uri.EscapeDataString(login)}", ct);
        using var response = await http.SendAsync(request, ct);
        await EnsureSuccessAsync(response, ct);
        var users = await response.Content.ReadFromJsonAsync<List<UserRepresentation>>(ct) ?? [];
        return users.Select(u => u.ToAccount()).FirstOrDefault(a => string.Equals(a.Login, login, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<CreatedAccount> CreateAsync(NewAccount account, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(account);
        var password = RandomNumberGenerator.GetString(PasswordAlphabet, 12);
        var user = new
        {
            username = account.Login,
            email = account.Email,
            firstName = account.FirstName,
            lastName = account.LastName,
            enabled = true,
            credentials = new[] { new { type = "password", value = password, temporary = true } },
        };

        using var create = await RequestAsync(HttpMethod.Post, "users", ct);
        create.Content = JsonContent.Create(user);
        using var created = await http.SendAsync(create, ct);
        if (created.StatusCode == HttpStatusCode.Conflict)
        {
            throw new ConflictException(
                $"В Keycloak уже есть пользователь «{account.Login}»{(account.Email is null ? string.Empty : $" или почта {account.Email}")}: выберите существующую учётную запись.");
        }

        await EnsureSuccessAsync(created, ct);
        var subject = created.Headers.Location?.Segments[^1]
            ?? throw new InvalidOperationException("Keycloak did not return the id of the created user.");

        try
        {
            await GrantRolesAsync(subject, account.Roles, ct);
            await JoinCompanyAsync(subject, ct);
        }
        catch
        {
            await DeleteAsync(subject, CancellationToken.None);
            throw;
        }

        return new CreatedAccount(new Account(subject, account.Login, account.Email, account.FirstName, account.LastName, true), password);
    }

    public async Task DeleteAsync(string subject, CancellationToken ct)
    {
        using var request = await RequestAsync(HttpMethod.Delete, $"users/{Uri.EscapeDataString(subject)}", ct);
        using var response = await http.SendAsync(request, ct);
        if (response.StatusCode != HttpStatusCode.NotFound)
        {
            await EnsureSuccessAsync(response, ct);
        }
    }

    public async Task JoinCompanyAsync(string subject, CancellationToken ct)
    {
        var alias = tenant.Required.Identifier;
        using var list = await RequestAsync(HttpMethod.Get, "organizations?briefRepresentation=true&max=1000", ct);
        using var listed = await http.SendAsync(list, ct);
        await EnsureSuccessAsync(listed, ct);
        var organization = (await listed.Content.ReadFromJsonAsync<List<OrganizationRepresentation>>(ct) ?? [])
            .FirstOrDefault(o => o.Alias == alias)
            ?? throw new InvalidOperationException($"Keycloak has no organization '{alias}' for the tenant.");

        using var join = await RequestAsync(HttpMethod.Post, $"organizations/{Uri.EscapeDataString(organization.Id)}/members", ct);
        join.Content = JsonContent.Create(subject);
        using var joined = await http.SendAsync(join, ct);
        if (joined.StatusCode != HttpStatusCode.Conflict)
        {
            await EnsureSuccessAsync(joined, ct);
        }
    }

    public async Task InviteAsync(string subject, TimeSpan lifespan, CancellationToken ct)
    {
        using var request = await RequestAsync(
            HttpMethod.Put,
            $"users/{Uri.EscapeDataString(subject)}/execute-actions-email?lifespan={(long)lifespan.TotalSeconds}",
            ct);
        request.Content = JsonContent.Create(new[] { "UPDATE_PASSWORD" });
        using var response = await http.SendAsync(request, ct);
        await EnsureSuccessAsync(response, ct);
    }

    private async Task GrantRolesAsync(string subject, IReadOnlyCollection<string> roles, CancellationToken ct)
    {
        if (roles.Count == 0)
        {
            return;
        }

        var representations = new List<RoleRepresentation>();
        foreach (var role in roles)
        {
            using var get = await RequestAsync(HttpMethod.Get, $"roles/{Uri.EscapeDataString(role)}", ct);
            using var found = await http.SendAsync(get, ct);
            await EnsureSuccessAsync(found, ct);
            representations.Add(await found.Content.ReadFromJsonAsync<RoleRepresentation>(ct)
                ?? throw new InvalidOperationException($"Keycloak returned no role {role}."));
        }

        using var map = await RequestAsync(HttpMethod.Post, $"users/{Uri.EscapeDataString(subject)}/role-mappings/realm", ct);
        map.Content = JsonContent.Create(representations);
        using var mapped = await http.SendAsync(map, ct);
        await EnsureSuccessAsync(mapped, ct);
    }

    private async Task<HttpRequestMessage> RequestAsync(HttpMethod method, string path, CancellationToken ct)
    {
        var (authority, clientId, secret) = Settings();
        using var token = await http.PostAsync(
            new Uri($"{authority}/protocol/openid-connect/token"),
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = clientId,
                ["client_secret"] = secret,
            }),
            ct);
        await EnsureSuccessAsync(token, ct);
        var accessToken = (await token.Content.ReadFromJsonAsync<TokenResponse>(ct))?.AccessToken
            ?? throw new InvalidOperationException("Keycloak returned no access token for the admin client.");

        // https://host/realms/leasecore → https://host/admin/realms/leasecore
        var admin = authority.Replace("/realms/", "/admin/realms/", StringComparison.Ordinal);
        var request = new HttpRequestMessage(method, new Uri($"{admin}/{path}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return request;
    }

    private (string Authority, string ClientId, string Secret) Settings()
    {
        var authority = configuration["Auth:Authority"]?.TrimEnd('/')
            ?? throw new InvalidOperationException("Auth:Authority is not configured.");
        var secret = configuration["Auth:Admin:ClientSecret"];
        return string.IsNullOrEmpty(secret)
            ? throw new DomainException("Проверка учётных записей в Keycloak не настроена (Auth:Admin:ClientSecret). Обратитесь к администратору системы.")
            : (authority, configuration["Auth:Admin:ClientId"] ?? "leasecore-api-admin", secret);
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

    private sealed record RoleRepresentation(string Id, string Name);

    private sealed record OrganizationRepresentation(string Id, string Alias);

    private sealed record UserRepresentation(string Id, string Username, string? Email, string? FirstName, string? LastName, bool Enabled)
    {
        public Account ToAccount() => new(Id, Username, Email, FirstName, LastName, Enabled);
    }
}
