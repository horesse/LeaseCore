using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using Microsoft.Extensions.Configuration;

namespace LeaseCore.Parties.Accounts;

/// <summary>
/// A Keycloak user; <see cref="Subject"/> is the user id, the <c>sub</c> of its tokens. <see cref="TwoFactor"/>: an
/// authenticator app is set up; <see cref="Actions"/> are what Keycloak asks at the next sign-in (<c>CONFIGURE_TOTP</c>…).
/// </summary>
public sealed record Account(
    string Subject, string Login, string? Email, string? FirstName, string? LastName, bool Enabled, bool EmailVerified = false,
    bool TwoFactor = false, DateTimeOffset? CreatedAt = null, IReadOnlyList<string>? Actions = null, bool Partner = false)
{
    /// <summary>The sign-in asks to set up an authenticator app.</summary>
    public bool TwoFactorRequired => Actions?.Contains(KeycloakAccounts.ConfigureTotp) == true;
}

/// <summary>
/// A new account (design A4): with <paramref name="SendLink"/> Keycloak mails a link to set the password, otherwise the
/// user signs in with a temporary password once and sets their own. <paramref name="Partner"/> gets the realm role of a
/// partner (ORG-8); <paramref name="RequireTwoFactor"/> makes the first sign-in set up an authenticator app.
/// </summary>
public sealed record NewAccount(
    string Login, string? Email, string? FirstName, string? LastName, bool Partner = false, bool RequireTwoFactor = false, bool SendLink = false);

/// <param name="TemporaryPassword">The password to hand over; <c>null</c> when Keycloak mailed a link.</param>
public sealed record CreatedAccount(Account Account, string? TemporaryPassword);

/// <summary>Design A2: the sign-in data of an account: when the password was set and the second factor.</summary>
public sealed record AccountCredentials(DateTimeOffset? PasswordChangedAt, bool TwoFactor);

/// <summary>Design A2: a Keycloak session of the account; <see cref="Id"/> is the <c>sid</c> of its tokens.</summary>
public sealed record AccountSession(string Id, string? IpAddress, DateTimeOffset Started, DateTimeOffset LastAccess);

/// <summary>
/// The accounts in Keycloak (design A1–A4): an employee or a partner is bound to an account that exists, or to one created
/// for them; the administrator of access manages them here, Keycloak keeps passwords, second factors and sessions.
/// </summary>
public interface IAccountDirectory
{
    /// <summary>The members of the current company's organization: every account that may sign in to it.</summary>
    Task<IReadOnlyList<Account>> MembersAsync(CancellationToken ct);

    Task<AccountCredentials> CredentialsAsync(string subject, CancellationToken ct);

    Task<IReadOnlyList<AccountSession>> SessionsAsync(string subject, CancellationToken ct);

    /// <summary>Ends every session of the account, or the one <paramref name="sessionId"/>.</summary>
    Task LogoutAsync(string subject, string? sessionId, CancellationToken ct);

    Task SetEnabledAsync(string subject, bool enabled, CancellationToken ct);

    /// <summary>Changes the e-mail; Keycloak asks to confirm it again.</summary>
    Task ChangeEmailAsync(string subject, string email, CancellationToken ct);

    /// <summary>Asks for (or stops asking for) an authenticator app at the next sign-in.</summary>
    Task RequireTwoFactorAsync(string subject, bool required, CancellationToken ct);

    /// <summary>
    /// A new password: with <paramref name="sendLink"/> Keycloak mails a link to set it (and returns <c>null</c>), otherwise
    /// a temporary one is returned to hand over.
    /// </summary>
    Task<string?> ResetPasswordAsync(string subject, bool sendLink, CancellationToken ct);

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
    /// <summary>Keycloak's required action that sets up an authenticator app.</summary>
    public const string ConfigureTotp = "CONFIGURE_TOTP";

    private const string UpdatePassword = "UPDATE_PASSWORD";

    /// <summary>How long a link to set a password works.</summary>
    private static readonly TimeSpan LinkLifespan = TimeSpan.FromMinutes(30);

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
        var password = account.SendLink ? null : NewPassword();
        var user = new
        {
            username = account.Login,
            email = account.Email,
            firstName = account.FirstName,
            lastName = account.LastName,
            enabled = true,
            credentials = password is null ? null : new[] { new { type = "password", value = password, temporary = true } },
            requiredActions = account.RequireTwoFactor ? new[] { ConfigureTotp } : [],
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
            if (account.Partner)
            {
                await GrantRolesAsync(subject, [Roles.Partner], ct);
            }

            await JoinCompanyAsync(subject, ct);
            if (account.SendLink)
            {
                await ExecuteActionsAsync(subject, account.RequireTwoFactor ? [UpdatePassword, ConfigureTotp] : [UpdatePassword], LinkLifespan, ct);
            }
        }
        catch
        {
            await DeleteAsync(subject, CancellationToken.None);
            throw;
        }

        return new CreatedAccount(
            new Account(
                subject, account.Login, account.Email, account.FirstName, account.LastName, true, Actions: account.RequireTwoFactor ? [ConfigureTotp] : [],
                Partner: account.Partner),
            password);
    }

    public async Task<IReadOnlyList<Account>> MembersAsync(CancellationToken ct)
    {
        var organization = await OrganizationAsync(ct);
        var partners = await RoleMembersAsync(Roles.Partner, ct);
        using var request = await RequestAsync(HttpMethod.Get, $"organizations/{Uri.EscapeDataString(organization)}/members?first=0&max=10000", ct);
        using var response = await http.SendAsync(request, ct);
        await EnsureSuccessAsync(response, ct);
        var users = await response.Content.ReadFromJsonAsync<List<UserRepresentation>>(ct) ?? [];
        return [.. users.Select(u => u.ToAccount(partners.Contains(u.Id)))];
    }

    public async Task<AccountCredentials> CredentialsAsync(string subject, CancellationToken ct)
    {
        using var request = await RequestAsync(HttpMethod.Get, $"users/{Uri.EscapeDataString(subject)}/credentials", ct);
        using var response = await http.SendAsync(request, ct);
        await EnsureSuccessAsync(response, ct);
        var credentials = await response.Content.ReadFromJsonAsync<List<CredentialRepresentation>>(ct) ?? [];
        var password = credentials.Where(c => c.Type == "password").Select(c => c.CreatedDate).FirstOrDefault();
        return new AccountCredentials(
            password is { } ms ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : null,
            credentials.Any(c => c.Type == "otp"));
    }

    public async Task<IReadOnlyList<AccountSession>> SessionsAsync(string subject, CancellationToken ct)
    {
        using var request = await RequestAsync(HttpMethod.Get, $"users/{Uri.EscapeDataString(subject)}/sessions", ct);
        using var response = await http.SendAsync(request, ct);
        await EnsureSuccessAsync(response, ct);
        var sessions = await response.Content.ReadFromJsonAsync<List<SessionRepresentation>>(ct) ?? [];
        return [.. sessions
            .Select(s => new AccountSession(s.Id, s.IpAddress, DateTimeOffset.FromUnixTimeMilliseconds(s.Start), DateTimeOffset.FromUnixTimeMilliseconds(s.LastAccess)))
            .OrderByDescending(s => s.LastAccess)];
    }

    public async Task LogoutAsync(string subject, string? sessionId, CancellationToken ct)
    {
        if (sessionId is not null)
        {
            // Only a session of this account: the administrator ends what the card shows.
            if ((await SessionsAsync(subject, ct)).All(s => s.Id != sessionId))
            {
                throw new NotFoundException("Сеанс уже завершён.");
            }

            using var one = await RequestAsync(HttpMethod.Delete, $"sessions/{Uri.EscapeDataString(sessionId)}", ct);
            using var ended = await http.SendAsync(one, ct);
            if (ended.StatusCode != HttpStatusCode.NotFound)
            {
                await EnsureSuccessAsync(ended, ct);
            }

            return;
        }

        using var request = await RequestAsync(HttpMethod.Post, $"users/{Uri.EscapeDataString(subject)}/logout", ct);
        using var response = await http.SendAsync(request, ct);
        await EnsureSuccessAsync(response, ct);
    }

    public Task SetEnabledAsync(string subject, bool enabled, CancellationToken ct) => UpdateAsync(subject, new { enabled }, ct);

    public Task ChangeEmailAsync(string subject, string email, CancellationToken ct) => UpdateAsync(subject, new { email, emailVerified = false }, ct);

    public async Task RequireTwoFactorAsync(string subject, bool required, CancellationToken ct)
    {
        var account = await FindAsync(subject, ct) ?? throw new NotFoundException("Учётная запись не найдена в Keycloak.");
        var actions = (account.Actions ?? []).Where(a => a != ConfigureTotp).ToList();
        if (required && !account.TwoFactor)
        {
            actions.Add(ConfigureTotp);
        }

        await UpdateAsync(subject, new { requiredActions = actions }, ct);
    }

    public async Task<string?> ResetPasswordAsync(string subject, bool sendLink, CancellationToken ct)
    {
        if (sendLink)
        {
            await ExecuteActionsAsync(subject, [UpdatePassword], LinkLifespan, ct);
            return null;
        }

        var password = NewPassword();
        using var request = await RequestAsync(HttpMethod.Put, $"users/{Uri.EscapeDataString(subject)}/reset-password", ct);
        request.Content = JsonContent.Create(new { type = "password", value = password, temporary = true });
        using var response = await http.SendAsync(request, ct);
        await EnsureSuccessAsync(response, ct);
        return password;
    }

    private async Task UpdateAsync(string subject, object changes, CancellationToken ct)
    {
        using var request = await RequestAsync(HttpMethod.Put, $"users/{Uri.EscapeDataString(subject)}", ct);
        request.Content = JsonContent.Create(changes);
        using var response = await http.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            throw new ConflictException("Эта почта уже есть у другой учётной записи.");
        }

        await EnsureSuccessAsync(response, ct);
    }

    private async Task ExecuteActionsAsync(string subject, string[] actions, TimeSpan lifespan, CancellationToken ct)
    {
        using var request = await RequestAsync(
            HttpMethod.Put,
            $"users/{Uri.EscapeDataString(subject)}/execute-actions-email?lifespan={(long)lifespan.TotalSeconds}",
            ct);
        request.Content = JsonContent.Create(actions);
        using var response = await http.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.BadRequest)
        {
            throw new DomainException("Keycloak не отправил письмо: у учётной записи нет почты или почта не настроена.");
        }

        await EnsureSuccessAsync(response, ct);
    }

    private async Task<HashSet<string>> RoleMembersAsync(string role, CancellationToken ct)
    {
        using var request = await RequestAsync(HttpMethod.Get, $"roles/{Uri.EscapeDataString(role)}/users?briefRepresentation=true&first=0&max=10000", ct);
        using var response = await http.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return [];
        }

        await EnsureSuccessAsync(response, ct);
        return [.. (await response.Content.ReadFromJsonAsync<List<UserRepresentation>>(ct) ?? []).Select(u => u.Id)];
    }

    private static string NewPassword() => RandomNumberGenerator.GetString(PasswordAlphabet, 12);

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
        var organization = await OrganizationAsync(ct);
        using var join = await RequestAsync(HttpMethod.Post, $"organizations/{Uri.EscapeDataString(organization)}/members", ct);
        join.Content = JsonContent.Create(subject);
        using var joined = await http.SendAsync(join, ct);
        if (joined.StatusCode != HttpStatusCode.Conflict)
        {
            await EnsureSuccessAsync(joined, ct);
        }
    }

    /// <summary>The id of the current company's organization in Keycloak (its alias is the tenant's).</summary>
    private async Task<string> OrganizationAsync(CancellationToken ct)
    {
        var alias = tenant.Required.Identifier;
        using var list = await RequestAsync(HttpMethod.Get, "organizations?briefRepresentation=true&max=1000", ct);
        using var listed = await http.SendAsync(list, ct);
        await EnsureSuccessAsync(listed, ct);
        return (await listed.Content.ReadFromJsonAsync<List<OrganizationRepresentation>>(ct) ?? [])
            .FirstOrDefault(o => o.Alias == alias)?.Id
            ?? throw new InvalidOperationException($"Keycloak has no organization '{alias}' for the tenant.");
    }

    public Task InviteAsync(string subject, TimeSpan lifespan, CancellationToken ct) => ExecuteActionsAsync(subject, [UpdatePassword], lifespan, ct);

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

    private sealed record UserRepresentation(
        string Id, string Username, string? Email, string? FirstName, string? LastName, bool Enabled, bool EmailVerified = false, bool Totp = false,
        long? CreatedTimestamp = null, List<string>? RequiredActions = null)
    {
        public Account ToAccount(bool partner = false) => new(
            Id, Username, Email, FirstName, LastName, Enabled, EmailVerified, Totp,
            CreatedTimestamp is { } ms ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : null, RequiredActions ?? [], partner);
    }

    private sealed record CredentialRepresentation(string Type, long? CreatedDate);

    private sealed record SessionRepresentation(string Id, string? IpAddress, long Start, long LastAccess);
}
