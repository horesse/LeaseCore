using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using LeaseCore.Infrastructure.Tenancy;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using OpenFga.Sdk.Client;
using OpenFga.Sdk.Client.Model;
using OpenFga.Sdk.Configuration;
using OpenFga.Sdk.Model;

namespace LeaseCore.Infrastructure.Authorization;

/// <summary>Where the OpenFGA server is and which store the API works in (docs/authorization.md).</summary>
/// <param name="ApiUrl"><c>ConnectionStrings:openfga</c>, e.g. <c>http://localhost:8080</c>.</param>
/// <param name="ApiToken"><c>Authorization:OpenFga:ApiToken</c>: a preshared key of the server, none in tests.</param>
/// <param name="StoreName"><c>Authorization:OpenFga:Store</c>: the prefix of the tenants' stores (<c>leasecore-neman</c>), each found by name, or created, at start.</param>
/// <param name="StoreId"><c>Authorization:OpenFga:StoreId</c>: a fixed store, which is then never looked up or created; only with a single tenant.</param>
/// <param name="SlowCall"><c>Authorization:OpenFga:SlowCallMs</c>: a call this long is logged and, at the 95th percentile, degrades the health check (ORG-23).</param>
public sealed record AccessSettings(Uri ApiUrl, string? ApiToken, string StoreName, string? StoreId, TimeSpan SlowCall)
{
    public const string ConnectionName = "openfga";

    public static AccessSettings From(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var url = configuration.GetConnectionString(ConnectionName)
            ?? throw new InvalidOperationException($"Connection string '{ConnectionName}' (the OpenFGA server) is not configured.");
        var section = configuration.GetSection("Authorization:OpenFga");
        return new AccessSettings(
            new Uri(url),
            NullIfEmpty(section["ApiToken"]),
            NullIfEmpty(section["Store"]) ?? "leasecore",
            NullIfEmpty(section["StoreId"]),
            TimeSpan.FromMilliseconds(section.GetValue("SlowCallMs", 250)));
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}

/// <summary>
/// The API's door to OpenFGA: the store and the model (<see cref="EnsureReadyAsync"/>, at start), the tuples
/// (<see cref="ReadAsync"/>, <see cref="ApplyAsync"/>) and the questions (<see cref="CallerRelationsAsync"/>,
/// <see cref="UnitsAsync"/>). Every question is asked of the model this API wrote, so a newer API that changed
/// the model does not change the answers of an older one running next to it. Every tenant has a store of its own
/// (docs/multitenancy.md): the same user and unit ids mean other people and units in another tenant, and a store's
/// reconciliation never touches another's tuples. Each call works in the store of the current tenant.
/// </summary>
public sealed partial class AccessStore(AccessSettings settings, CurrentTenant tenant, IHttpClientFactory http, AccessMetrics metrics, ILogger<AccessStore> logger)
{
    /// <summary>OpenFGA's limit of tuples in one write.</summary>
    private const int WriteChunk = 100;

    private readonly SemaphoreSlim _ready = new(1, 1);

    private readonly ConcurrentDictionary<string, Ready> _stores = new(StringComparer.Ordinal);

    /// <summary>The current tenant's store, once it is ready.</summary>
    public string? StoreId => _stores.GetValueOrDefault(tenant.Required.Id)?.StoreId;

    /// <summary>The model the current tenant's store is asked with, once it is ready.</summary>
    public string? ModelId => _stores.GetValueOrDefault(tenant.Required.Id)?.ModelId;

    /// <summary>The store of a tenant: <c>Authorization:OpenFga:Store</c> and the tenant's code.</summary>
    public string StoreName(LeaseCoreTenant of)
    {
        ArgumentNullException.ThrowIfNull(of);
        return $"{settings.StoreName}-{of.Id}";
    }

    /// <summary>
    /// Deletes the company's store with its tuples (docs/platform.md, «Удаление компании»); a fixed store
    /// (<c>Authorization:OpenFga:StoreId</c>) is never deleted.
    /// </summary>
    public async Task DeleteStoreAsync(LeaseCoreTenant of, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(of);
        if (settings.StoreId is not null)
        {
            return;
        }

        _stores.TryRemove(of.Id, out _);
        var client = new OpenFgaClient(Configuration(null), http.CreateClient(AccessSettings.ConnectionName));
        while (await FindStoreAsync(client, StoreName(of), ct) is { } storeId)
        {
            client.StoreId = storeId;
            await client.DeleteStore(cancellationToken: ct);
            StoreDeleted(logger, StoreName(of), storeId);
        }
    }

    /// <summary>
    /// Finds the current tenant's store by name (creates it the first time) and writes the model when the latest one in
    /// the store differs from <see cref="AccessModel.Json"/>. Runs once per tenant and process; every call after the first
    /// returns at once.
    /// </summary>
    public async Task EnsureReadyAsync(CancellationToken ct) => await ReadyAsync(ct);

    private async Task<Ready> ReadyAsync(CancellationToken ct)
    {
        var current = tenant.Required;
        if (_stores.TryGetValue(current.Id, out var ready))
        {
            return ready;
        }

        await _ready.WaitAsync(ct);
        try
        {
            if (_stores.TryGetValue(current.Id, out ready))
            {
                return ready;
            }

            if (settings.StoreId is not null && tenant.All.Count > 1)
            {
                throw new InvalidOperationException("Authorization:OpenFga:StoreId fixes one store, but there are several tenants: each needs a store of its own.");
            }

            var storeName = StoreName(current);
            var client = new OpenFgaClient(Configuration(settings.StoreId), http.CreateClient(AccessSettings.ConnectionName));
            var storeId = settings.StoreId ?? await FindOrCreateStoreAsync(client, storeName, ct);
            client.StoreId = storeId;

            var wanted = WriteAuthorizationModelRequest.FromJson(AccessModel.Json());
            var latest = (await LatestModelAsync(client, ct))?.AuthorizationModel;
            var modelId = latest is not null && SameModel(latest, wanted)
                ? latest.Id
                : (await client.WriteAuthorizationModel(
                    new ClientWriteAuthorizationModelRequest { SchemaVersion = wanted.SchemaVersion, TypeDefinitions = wanted.TypeDefinitions, Conditions = wanted.Conditions },
                    cancellationToken: ct)).AuthorizationModelId;
            if (latest?.Id != modelId)
            {
                ModelWritten(logger, storeId, modelId);
            }

            client.AuthorizationModelId = modelId;
            ready = new Ready(client, storeId, modelId);
            _stores[current.Id] = ready;
            return ready;
        }
        finally
        {
            _ready.Release();
        }
    }

    /// <summary>The tuples that match: an object (<c>org_unit:3</c>) or a type (<c>org_unit:</c>, then with a user), a relation, a user; nothing for all of them.</summary>
    public async Task<IReadOnlyList<AccessTuple>> ReadAsync(string? user, string? relation, string? @object, CancellationToken ct)
    {
        var client = await ClientAsync(ct);
        var request = user is null && relation is null && @object is null
            ? new ClientReadRequest()
            : new ClientReadRequest { User = user, Relation = relation, Object = @object };
        var tuples = new List<AccessTuple>();
        string? continuation = null;
        do
        {
            var page = await metrics.TimeAsync("read", () => client.Read(request, new ClientReadOptions { PageSize = 100, ContinuationToken = continuation }, ct));
            tuples.AddRange(page.Tuples.Select(t => FromKey(t.Key)));
            continuation = string.IsNullOrEmpty(page.ContinuationToken) ? null : page.ContinuationToken;
        }
        while (continuation is not null);

        return tuples;
    }

    /// <summary>Deletes, then writes, in chunks OpenFGA accepts. A tuple already gone or already there is not an error: a retried message applies again harmlessly.</summary>
    public async Task ApplyAsync(AccessChanges changes, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(changes);
        var client = await ClientAsync(ct);
        var options = new ClientWriteOptions
        {
            Conflict = new ConflictOptions { OnDuplicateWrites = OnDuplicateWrites.Ignore, OnMissingDeletes = OnMissingDeletes.Ignore },
        };

        // A tuple whose expiry moved is deleted and written again; OpenFGA refuses both in one request.
        foreach (var chunk in changes.Deletes.Chunk(WriteChunk))
        {
            await metrics.TimeAsync("write", () => client.Write(
                new ClientWriteRequest { Deletes = chunk.Select(t => new ClientTupleKeyWithoutCondition { User = t.User, Relation = t.Relation, Object = t.Object }).ToList() },
                options,
                ct));
        }

        foreach (var chunk in changes.Writes.Chunk(WriteChunk))
        {
            await metrics.TimeAsync("write", () => client.Write(new ClientWriteRequest { Writes = chunk.Select(ToKey).ToList() }, options, ct));
        }
    }

    /// <summary>
    /// What <paramref name="subject"/> holds at <paramref name="now"/>: the relations of their account
    /// (<see cref="AccessModel.CallerRelations"/>), with the realm roles of their token and their account's company as
    /// contextual tuples (an account is never stored: it is whoever signs in), and the unit
    /// permissions they hold in the whole company. One batch check for all of them.
    /// </summary>
    public async Task<CallerRelations> CallerRelationsAsync(string subject, IEnumerable<string> roles, DateTimeOffset now, CancellationToken ct)
    {
        var client = await ClientAsync(ct);
        var user = AccessModel.User(subject);
        var contextual = roles.Where(AccessModel.RoleRelations.ContainsKey).Distinct()
            .Select(r => new TupleKey(user, "assignee", AccessModel.Role(r)))
            .Append(new TupleKey(AccessModel.Company, AccessModel.AccountRelations.Company, AccessModel.Account(subject)))
            .ToList();
        var context = new Dictionary<string, object> { ["current_time"] = Timestamp(now) };
        var checks = AccessModel.CallerRelations
            .Select(relation => (Object: AccessModel.Account(subject), Relation: relation, Id: "a-" + relation.Replace('_', '-')))
            .Concat(AccessModel.UnitPermissions.Select(p => (Object: AccessModel.Company, Relation: AccessModel.RelationOf(p), Id: "c-" + p.Replace('.', '-'))))
            .Select(c => new ClientBatchCheckItem
            {
                User = user,
                Relation = c.Relation,
                Object = c.Object,
                CorrelationId = c.Id,
                Context = context,
                ContextualTuples = new ContextualTupleKeys(contextual),
            })
            .ToList();
        var response = await metrics.TimeAsync("check", () => client.BatchCheck(new ClientBatchCheckRequest { Checks = checks }, cancellationToken: ct));
        if (response.Result.FirstOrDefault(r => r.Error is not null) is { } failed)
        {
            throw new InvalidOperationException($"OpenFGA could not check {failed.Request.Relation}: {failed.Error!.Message}");
        }

        var allowed = response.Result.Where(r => r.Allowed).ToList();
        return new CallerRelations(
            [.. allowed.Where(r => r.Request.Object.StartsWith(AccessModel.AccountType + ":", StringComparison.Ordinal)).Select(r => r.Request.Relation).Order(StringComparer.Ordinal)],
            [.. allowed.Where(r => r.Request.Object == AccessModel.Company).Select(r => r.Request.Relation).Order(StringComparer.Ordinal)]);
    }

    /// <summary>
    /// The org units where <paramref name="subject"/> has <paramref name="relation"/> (a unit permission) at
    /// <paramref name="now"/>: their ids.
    /// </summary>
    public async Task<IReadOnlyList<long>> UnitsAsync(string subject, string relation, DateTimeOffset now, CancellationToken ct)
    {
        var client = await ClientAsync(ct);
        var response = await metrics.TimeAsync("list_objects", () => client.ListObjects(
            new ClientListObjectsRequest
            {
                User = AccessModel.User(subject),
                Relation = relation,
                Type = AccessModel.UnitType,
                Context = new Dictionary<string, object> { ["current_time"] = Timestamp(now) },
            },
            cancellationToken: ct));
        return response.Objects.Select(AccessModel.UnitId).OfType<long>().Order().ToArray();
    }

    private ClientConfiguration Configuration(string? storeId) => new()
    {
        // The SDK wants the URL without a trailing slash.
        ApiUrl = settings.ApiUrl.ToString().TrimEnd('/'),
        StoreId = storeId,
        Credentials = settings.ApiToken is { } token
            ? new Credentials { Method = CredentialsMethod.ApiToken, Config = new CredentialsConfig { ApiToken = token } }
            : null,
    };

    private async Task<OpenFgaClient> ClientAsync(CancellationToken ct) => (await ReadyAsync(ct)).Client;

    private async Task<string> FindOrCreateStoreAsync(OpenFgaClient client, string storeName, CancellationToken ct)
    {
        var existing = await FindStoreAsync(client, storeName, ct);
        if (existing is not null)
        {
            return existing;
        }

        var created = await client.CreateStore(new ClientCreateStoreRequest { Name = storeName }, cancellationToken: ct);
        StoreCreated(logger, storeName, created.Id);

        // Two APIs starting on an empty server may both create one; each then takes the older, so both use the same.
        return await FindStoreAsync(client, storeName, ct) ?? created.Id;
    }

    private async Task<string?> FindStoreAsync(OpenFgaClient client, string storeName, CancellationToken ct)
    {
        var stores = new List<Store>();
        string? continuation = null;
        do
        {
            var page = await client.ListStores(null, new ClientListStoresOptions { PageSize = 100, ContinuationToken = continuation }, ct);
            stores.AddRange(page.Stores);
            continuation = string.IsNullOrEmpty(page.ContinuationToken) ? null : page.ContinuationToken;
        }
        while (continuation is not null);

        return stores.Where(s => s.Name == storeName).OrderBy(s => s.CreatedAt).ThenBy(s => s.Id, StringComparer.Ordinal).FirstOrDefault()?.Id;
    }

    private static async Task<ReadAuthorizationModelResponse?> LatestModelAsync(OpenFgaClient client, CancellationToken ct)
    {
        var models = await client.ReadAuthorizationModels(new ClientReadAuthorizationModelsOptions { PageSize = 1 }, ct);
        return models.AuthorizationModels.Count == 0 ? null : await client.ReadLatestAuthorizationModel(cancellationToken: ct);
    }

    /// <summary>Compared in the SDK's own serialization of both, so field order and defaults do not count.</summary>
    private static bool SameModel(AuthorizationModel stored, WriteAuthorizationModelRequest wanted)
    {
        var have = new WriteAuthorizationModelRequest(stored.TypeDefinitions, stored.SchemaVersion, stored.Conditions ?? []);
        return JsonNode.DeepEquals(JsonNode.Parse(have.ToJson()), JsonNode.Parse(wanted.ToJson()));
    }

    private static ClientTupleKey ToKey(AccessTuple tuple) => new()
    {
        User = tuple.User,
        Relation = tuple.Relation,
        Object = tuple.Object,
        Condition = tuple.Period is { } period
            ? new RelationshipCondition
            {
                Name = AccessModel.PeriodCondition,
                Context = new Dictionary<string, object> { ["starts_at"] = Timestamp(period.StartsAt), ["ends_at"] = Timestamp(period.EndsAt) },
            }
            : null,
    };

    private static AccessTuple FromKey(TupleKey key)
    {
        AccessPeriod? period = null;
        if (key.Condition is { Name: AccessModel.PeriodCondition, Context: { } context }
            && JsonSerializer.SerializeToNode(context) is { } values
            && values["starts_at"]?.GetValue<string>() is { } starts
            && values["ends_at"]?.GetValue<string>() is { } ends)
        {
            period = new AccessPeriod(Parse(starts), Parse(ends));
        }

        return new AccessTuple(key.User, key.Relation, key.Object, period);
    }

    private static DateTimeOffset Parse(string value) => DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

    private static string Timestamp(DateTimeOffset at) => at.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private sealed record Ready(OpenFgaClient Client, string StoreId, string ModelId);

    [LoggerMessage(Level = LogLevel.Information, Message = "OpenFGA store {Store} deleted: {StoreId}")]
    private static partial void StoreDeleted(ILogger logger, string store, string storeId);

    [LoggerMessage(Level = LogLevel.Information, Message = "OpenFGA store {Store} created: {StoreId}")]
    private static partial void StoreCreated(ILogger logger, string store, string storeId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Authorization model written to OpenFGA store {StoreId}: {ModelId}")]
    private static partial void ModelWritten(ILogger logger, string storeId, string modelId);
}

/// <summary>
/// What OpenFGA said about a caller: the relations of their account (the policies and the permissions held anywhere) and
/// the unit permissions held in the whole company, by relation name.
/// </summary>
public sealed record CallerRelations(IReadOnlyList<string> Account, IReadOnlyList<string> CompanyWide);

/// <summary>The company's OpenFGA store as a place of its data: it goes with the company.</summary>
internal sealed class AccessStoreTenants(AccessStore store) : ITenantResource
{
    // The store is found or created on the company's first question (AccessStore.EnsureReadyAsync).
    public Task RegisterAsync(LeaseCoreTenant tenant, CancellationToken ct) => Task.CompletedTask;

    public Task PrepareAsync(LeaseCoreTenant tenant, CancellationToken ct) => Task.CompletedTask;

    public Task DeleteAsync(LeaseCoreTenant tenant, CancellationToken ct) => store.DeleteStoreAsync(tenant, ct);
}
