using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Parties.Accounts;

public sealed record DirectorySettings(bool Enabled, string Url, string UsersDn, string BindDn, bool HasPassword);

public sealed record SaveDirectorySettings(bool Enabled, string Url, string UsersDn, string BindDn, string? Password);

public sealed record DirectorySyncResult(int Added, int Updated, int Failed);

public interface IActiveDirectory
{
    Task<DirectorySettings> ReadAsync(CancellationToken ct);
    Task<DirectorySettings> SaveAsync(SaveDirectorySettings settings, CancellationToken ct);
    Task TestAsync(SaveDirectorySettings settings, CancellationToken ct);
    Task<DirectorySyncResult> SyncAsync(CancellationToken ct);
}

internal sealed partial class KeycloakAccounts
{
    private const string DirectoryName = "LeaseCore Active Directory";
    private const string StorageProvider = "org.keycloak.storage.UserStorageProvider";
    private const string MaskedSecret = "**********";

    public async Task<DirectorySettings> ReadAsync(CancellationToken ct) =>
        (await DirectoryComponentAsync(ct))?.ToSettings() ?? new(false, "", "", "", false);

    public async Task TestAsync(SaveDirectorySettings settings, CancellationToken ct) =>
        await TestBindAsync(settings, await DirectoryComponentAsync(ct), ct);

    public async Task<DirectorySettings> SaveAsync(SaveDirectorySettings settings, CancellationToken ct)
    {
        var existing = await DirectoryComponentAsync(ct);
        if (existing is null && !settings.Enabled && string.IsNullOrWhiteSpace(settings.Url))
        {
            return new(false, "", "", "", false);
        }

        var password = BindPassword(settings, existing);
        var before = existing?.ToSettings();
        if (settings.Enabled && (before is null || !before.Enabled || before.Url != settings.Url || before.BindDn != settings.BindDn
            || before.UsersDn != settings.UsersDn || password != MaskedSecret))
        {
            await TestBindAsync(settings, existing, ct);
        }

        var realmId = existing?.ParentId ?? (await DirectoryGetAsync<DirectoryRealm>("", ct)).Id;
        // A fixed component id for each realm keeps parallel first-time saves from creating two providers.
        var id = existing?.Id ?? new Guid(SHA256.HashData(Encoding.UTF8.GetBytes($"{realmId}/{DirectoryName}"))[..16]).ToString();
        var config = existing?.Config ?? new Dictionary<string, string[]>(StringComparer.Ordinal);
        config["enabled"] = [settings.Enabled ? "true" : "false"];
        config["connectionUrl"] = [settings.Url];
        config["usersDn"] = [settings.UsersDn];
        config["bindDn"] = [settings.BindDn];
        config["bindCredential"] = [password];
        config["vendor"] = ["ad"];
        config["authType"] = ["simple"];
        config["editMode"] = ["READ_ONLY"];
        config["importEnabled"] = ["true"];
        config["syncRegistrations"] = ["false"];
        config["usernameLDAPAttribute"] = ["sAMAccountName"];
        config["rdnLDAPAttribute"] = ["cn"];
        config["uuidLDAPAttribute"] = ["objectGUID"];
        config["userObjectClasses"] = ["person, organizationalPerson, user"];
        config["searchScope"] = ["2"];
        config["referral"] = ["ignore"];
        config["connectionPooling"] = ["false"];
        config["useTruststoreSpi"] = ["always"];
        config["connectionTimeout"] = ["5000"];
        config["readTimeout"] = ["10000"];
        config["pagination"] = ["true"];
        config["fullSyncPeriod"] = ["-1"];
        config["changedSyncPeriod"] = ["-1"];

        using var request = await RequestAsync(existing is null ? HttpMethod.Post : HttpMethod.Put,
            existing is null ? "components" : $"components/{Uri.EscapeDataString(id)}", ct);
        request.Content = JsonContent.Create(new DirectoryComponent(id, realmId, DirectoryName, "ldap", config));
        using var response = await http.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            throw new ConflictException("Настройки каталога уже изменены. Обновите страницу.");
        }

        EnsureDirectoryResponse(response, "сохранить настройки каталога");
        return new(settings.Enabled, settings.Url, settings.UsersDn, settings.BindDn, true);
    }

    public async Task<DirectorySyncResult> SyncAsync(CancellationToken ct)
    {
        var component = await DirectoryComponentAsync(ct);
        if (component is null || !component.ToSettings().Enabled)
        {
            throw new ConflictException("Сначала включите и сохраните подключение к Active Directory.");
        }

        using var request = await RequestAsync(HttpMethod.Post,
            $"user-storage/{Uri.EscapeDataString(component.Id)}/sync?action=triggerFullSync", ct);
        using var response = await http.SendAsync(request, ct);
        EnsureDirectoryResponse(response, "синхронизировать каталог");
        return await response.Content.ReadFromJsonAsync<DirectorySyncResult>(ct)
            ?? throw new InvalidOperationException("Keycloak did not return a directory sync result.");
    }

    private async Task TestBindAsync(SaveDirectorySettings settings, DirectoryComponent? existing, CancellationToken ct)
    {
        var password = BindPassword(settings, existing);
        using var request = await RequestAsync(HttpMethod.Post, "testLDAPConnection", ct);
        request.Content = JsonContent.Create(new
        {
            action = "testAuthentication",
            connectionUrl = settings.Url,
            settings.BindDn,
            bindCredential = password,
            componentId = password == MaskedSecret ? existing?.Id : null,
            useTruststoreSpi = "always",
            connectionTimeout = "5000",
            startTls = "false",
            authType = "simple",
        });
        using var response = await http.SendAsync(request, ct);
        EnsureDirectoryResponse(response, "подключиться к каталогу. Проверьте LDAPS, сертификат и учётные данные");
    }

    private async Task<DirectoryComponent?> DirectoryComponentAsync(CancellationToken ct)
    {
        var components = await DirectoryGetAsync<DirectoryComponent[]>(
            $"components?type={StorageProvider}&name={Uri.EscapeDataString(DirectoryName)}", ct);
        return components.SingleOrDefault(c => c.Name == DirectoryName && c.ProviderId == "ldap");
    }

    private async Task<T> DirectoryGetAsync<T>(string path, CancellationToken ct)
    {
        using var request = await RequestAsync(HttpMethod.Get, path, ct);
        using var response = await http.SendAsync(request, ct);
        EnsureDirectoryResponse(response, "прочитать настройки каталога");
        return await response.Content.ReadFromJsonAsync<T>(ct)
            ?? throw new InvalidOperationException("Keycloak did not return the directory configuration.");
    }

    private static string BindPassword(SaveDirectorySettings settings, DirectoryComponent? existing)
    {
        if (!string.IsNullOrEmpty(settings.Password) && settings.Password != MaskedSecret)
        {
            return settings.Password;
        }

        var saved = existing?.ToSettings();
        if (saved is { HasPassword: true } && saved.Url == settings.Url && saved.BindDn == settings.BindDn)
        {
            return MaskedSecret;
        }

        throw new DomainException("Введите пароль служебной учётной записи. При смене адреса или Bind DN пароль нужно ввести снова.");
    }

    private static void EnsureDirectoryResponse(HttpResponseMessage response, string action)
    {
        if (!response.IsSuccessStatusCode)
        {
            // Keycloak error text can contain LDAP configuration. Keep it out of API responses and logs.
            throw new DomainException($"Keycloak не смог {action} (HTTP {(int)response.StatusCode}).");
        }
    }

    private sealed record DirectoryRealm(string Id);

    private sealed record DirectoryComponent(string Id, string ParentId, string Name, string ProviderId, Dictionary<string, string[]> Config)
    {
        public string ProviderType => StorageProvider;

        public DirectorySettings ToSettings() => new(
            First("enabled") == "true", First("connectionUrl"), First("usersDn"), First("bindDn"), First("bindCredential").Length > 0);

        private string First(string key) => Config.GetValueOrDefault(key)?.FirstOrDefault() ?? "";
    }
}
