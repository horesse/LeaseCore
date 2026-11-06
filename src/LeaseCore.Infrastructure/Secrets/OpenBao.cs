using System.Collections.Concurrent;
using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;

namespace LeaseCore.Infrastructure.Secrets;

/// <summary>
/// The address and the AppRole of a process in OpenBao (docs/operations.md, «Секреты»):
/// <c>ConnectionStrings:openbao</c> = <c>Endpoint=http://openbao:8200;RoleId=…;SecretId=…</c>. The platform writes the
/// companies' secrets with its role, LeaseCore reads them with its own (deploy/openbao).
/// </summary>
public sealed record OpenBaoConnection(Uri Endpoint, string RoleId, string SecretId)
{
    public const string ConnectionName = "openbao";

    /// <summary>The process's OpenBao, <see langword="null"/> when it has none configured.</summary>
    public static OpenBaoConnection? Of(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return configuration.GetConnectionString(ConnectionName) is { Length: > 0 } value ? Parse(value) : null;
    }

    public static OpenBaoConnection Parse(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        var builder = new DbConnectionStringBuilder { ConnectionString = value };
        string Part(string name) => builder.TryGetValue(name, out var part) && part?.ToString() is { Length: > 0 } text
            ? text
            : throw new FormatException($"В строке OpenBao нет {name}: Endpoint=http://openbao:8200;RoleId=…;SecretId=…");
        return Uri.TryCreate(Part("Endpoint"), UriKind.Absolute, out var endpoint) && endpoint.Scheme is "http" or "https"
            ? new OpenBaoConnection(endpoint, Part("RoleId"), Part("SecretId"))
            : throw new FormatException("Endpoint OpenBao: адрес http или https, например http://openbao:8200.");
    }
}

/// <summary>
/// A KV v2 store of OpenBao, mount <c>leasecore</c>: reads, writes and deletes a secret by its path, logged in with the
/// process's AppRole. The token is kept until a minute before it ends; a 403 logs in again once.
/// </summary>
public sealed class OpenBaoClient(OpenBaoConnection connection, HttpClient http)
{
    public const string Mount = "leasecore";

    private readonly SemaphoreSlim _login = new(1, 1);
    private (string Token, DateTimeOffset Until)? _token;

    /// <summary>The fields of the secret at <paramref name="path"/>, <see langword="null"/> when there is none.</summary>
    public async Task<IReadOnlyDictionary<string, string>?> ReadAsync(string path, CancellationToken ct)
    {
        using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, Data(path)), ct);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        await EnsureAsync(response, ct);
        var body = await response.Content.ReadFromJsonAsync<JsonObject>(ct);
        return body?["data"]?["data"] is JsonObject data
            ? data.Where(p => p.Value is not null).ToDictionary(p => p.Key, p => p.Value!.GetValue<string>(), StringComparer.Ordinal)
            : null;
    }

    public async Task WriteAsync(string path, IReadOnlyDictionary<string, string> fields, CancellationToken ct)
    {
        using var response = await SendAsync(
            () => new HttpRequestMessage(HttpMethod.Post, Data(path)) { Content = JsonContent.Create(new { data = fields }) }, ct);
        await EnsureAsync(response, ct);
    }

    /// <summary>Deletes the secret with every version of it; a secret that is not there is no error.</summary>
    public async Task DeleteAsync(string path, CancellationToken ct)
    {
        using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Delete, new Uri(connection.Endpoint, $"v1/{Mount}/metadata/{path}")), ct);
        if (response.StatusCode != HttpStatusCode.NotFound)
        {
            await EnsureAsync(response, ct);
        }
    }

    private Uri Data(string path) => new(connection.Endpoint, $"v1/{Mount}/data/{path}");

    private async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> request, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var message = request();
            message.Headers.Add("X-Vault-Token", await TokenAsync(ct));
            var response = await http.SendAsync(message, ct);
            if (response.StatusCode != HttpStatusCode.Forbidden || attempt > 0)
            {
                return response;
            }

            // The token ended or was revoked: log in again once.
            response.Dispose();
            _token = null;
        }
    }

    private async Task<string> TokenAsync(CancellationToken ct)
    {
        if (_token is { } kept && kept.Until > DateTimeOffset.UtcNow)
        {
            return kept.Token;
        }

        await _login.WaitAsync(ct);
        try
        {
            if (_token is { } again && again.Until > DateTimeOffset.UtcNow)
            {
                return again.Token;
            }

            using var response = await http.PostAsJsonAsync(
                new Uri(connection.Endpoint, "v1/auth/approle/login"), new { role_id = connection.RoleId, secret_id = connection.SecretId }, ct);
            await EnsureAsync(response, ct);
            var auth = (await response.Content.ReadFromJsonAsync<JsonObject>(ct))?["auth"]
                ?? throw new HttpRequestException("OpenBao answered the login without a token.");
            var token = auth["client_token"]!.GetValue<string>();
            var lease = TimeSpan.FromSeconds(auth["lease_duration"]?.GetValue<int>() ?? 300);
            _token = (token, DateTimeOffset.UtcNow + lease - TimeSpan.FromMinutes(1));
            return token;
        }
        finally
        {
            _login.Release();
        }
    }

    private static async Task EnsureAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            throw new HttpRequestException($"OpenBao answered {(int)response.StatusCode}: {body}", null, response.StatusCode);
        }
    }
}

/// <summary>
/// The company's own PostgreSQL role (docs/multitenancy.md, «Роль на компанию»): it owns the company's database and logs
/// in to that one only, so a leaked connection string opens no other company. Its password lives in OpenBao at
/// <c>leasecore/tenants/&lt;id&gt;/database</c>; the platform writes it, LeaseCore reads it.
/// </summary>
public static class TenantSecrets
{
    private static readonly ConcurrentDictionary<OpenBaoConnection, OpenBaoClient> Clients = new();
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private static readonly ConcurrentDictionary<string, (string Password, DateTimeOffset Until)> Passwords = new(StringComparer.Ordinal);
    private static readonly TimeSpan Keep = TimeSpan.FromMinutes(5);

    /// <summary>What the names of the companies' roles begin with.</summary>
    public const string RolePrefix = "lc_";

    /// <summary>The role of a company: <c>lc_</c> and its code, dashes as underscores.</summary>
    public static string RoleOf(string tenantId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tenantId);
        return RolePrefix + tenantId.Replace('-', '_');
    }

    /// <summary>The path of the company's database secret in the store.</summary>
    public static string DatabasePath(string tenantId) => $"tenants/{tenantId}/database";

    /// <summary>The client of the process's OpenBao, <see langword="null"/> when it has none configured.</summary>
    public static OpenBaoClient? Client(IConfiguration configuration) =>
        OpenBaoConnection.Of(configuration) is { } connection ? Clients.GetOrAdd(connection, c => new OpenBaoClient(c, Http)) : null;

    /// <summary>
    /// The password of the company's role, read from OpenBao and kept for a few minutes: the catalog builds the companies'
    /// connections on every change of it.
    /// </summary>
    public static string Password(IConfiguration configuration, string tenantId)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (Passwords.TryGetValue(tenantId, out var kept) && kept.Until > DateTimeOffset.UtcNow)
        {
            return kept.Password;
        }

        var client = Client(configuration)
            ?? throw new InvalidOperationException($"The company {tenantId} logs in with its own role: set ConnectionStrings:{OpenBaoConnection.ConnectionName}, LeaseCore's OpenBao.");
        var secret = Task.Run(() => client.ReadAsync(DatabasePath(tenantId), CancellationToken.None)).GetAwaiter().GetResult();
        var password = secret is not null && secret.TryGetValue("password", out var value)
            ? value
            : throw new InvalidOperationException($"OpenBao has no password of the company {tenantId}'s role.");
        Passwords[tenantId] = (password, DateTimeOffset.UtcNow + Keep);
        return password;
    }

    /// <summary>Forgets the kept password of the company: its secret changed.</summary>
    public static void Forget(string tenantId) => Passwords.TryRemove(tenantId, out _);
}
