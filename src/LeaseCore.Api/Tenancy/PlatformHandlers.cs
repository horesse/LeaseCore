using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.Parties.Contracts;
using LeaseCore.Platform.Contracts;
using Wolverine;

namespace LeaseCore.Api.Tenancy;

/// <summary>
/// The platform changed a company (docs/platform.md): every process of the API takes the record as it is. A company this
/// process has not met yet (it started before the platform added it, and another process prepared it) joins the catalog.
/// </summary>
public static class TenantChangedHandler
{
    /// <summary>A process that sees a company moved to another database stops, so its orchestrator starts it again on the new one.</summary>
    public const string RestartOnMoveKey = "Tenancy:RestartOnMove";

    /// <summary>The platform's status of a deleted company: LeaseCore's catalog never has it, the platform sends it once.</summary>
    public const string DeletedStatus = "Deleted";

    public static async Task Handle(
        TenantChanged message, TenantCatalog catalog, TenantDatabases databases, IConfiguration configuration, ILogger<TenantDatabases> logger,
        IHostApplicationLifetime lifetime, CancellationToken ct)
    {
        var record = message.Tenant;
        var restart = configuration.GetValue(RestartOnMoveKey, true);
        if (record.Status == DeletedStatus)
        {
            // The platform dropped the company's data (docs/platform.md, «Удаление компании»). The stores of Marten and
            // Wolverine forget a database only with the process, as after a move.
            if (catalog.Remove(record.Id))
            {
                TenancyLog.Deleted(logger, record.Id, restart);
                if (restart)
                {
                    lifetime.StopApplication();
                }
            }

            return;
        }

        var state = TenantCatalog.StateOf(record);
        if (catalog.Find(record.Id) is { } known && TenantCatalog.TenantOf(record, configuration) is var moved && moved.ConnectionString != known.ConnectionString)
        {
            // Marten's and Wolverine's stores keep a company's database for the life of the process: the process starts
            // again and reads the catalog anew (docs/operations.md, «Перенос между кластерами»). The company stays read-only
            // until then: the old database refuses writes.
            catalog.Update(record.Id, record.Name, state);
            TenancyLog.Moved(logger, record.Id, record.Cluster, record.Database, restart);
            if (restart)
            {
                lifetime.StopApplication();
            }
            else
            {
                catalog.Relocate(moved);
            }

            return;
        }

        if (catalog.Find(record.Id) is null)
        {
            if (await databases.AddAsync(TenantCatalog.TenantOf(record, configuration), state, ct))
            {
                TenancyLog.Added(logger, record.Id, state.Status);
            }

            return;
        }

        catalog.Update(record.Id, record.Name, state);
        TenancyLog.Changed(logger, record.Id, state.Status, state.Features?.Count ?? 0);
    }
}

/// <summary>
/// The platform moves a company to another cluster and asks for its schema in the new, empty database: the modules'
/// migrations and the tables of Marten and Wolverine, without rows; the logical replication copies them next.
/// </summary>
public static class TenantMoveSchemaHandler
{
    public static async Task<object> Handle(
        TenantMoveSchemaRequested message, TenantCatalog catalog, TenantDatabases databases, IConfiguration configuration,
        ILogger<TenantDatabases> logger, CancellationToken ct)
    {
        var record = message.Tenant;
        try
        {
            var source = catalog.Find(record.Id) ?? throw new InvalidOperationException($"Компании {record.Id} нет в каталоге LeaseCore.");
            var target = TenantCatalog.TenantOf(record with { Cluster = message.Cluster, Database = message.Database }, configuration);
            await databases.CopySchemaAsync(source, target, ct);
            TenancyLog.MoveSchemaPrepared(logger, record.Id, message.Cluster, message.Database);
            return new TenantMoveSchemaPrepared(message.MoveId, record.Id);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            TenancyLog.MoveSchemaFailed(logger, e, record.Id, message.Cluster);
            return new TenantMoveSchemaFailed(message.MoveId, record.Id, e.Message);
        }
    }
}

/// <summary>
/// The platform restored a company's database at a moment beside the current one and switches the company to it: the
/// copy's schema is as old as the moment, so the modules' migrations and the tables of Marten and Wolverine bring it to
/// this version first, as the migrator would. The rows stay as they were at the moment.
/// </summary>
public static class TenantRestoreSchemaHandler
{
    public static async Task<object> Handle(
        TenantRestoreSchemaRequested message, TenantCatalog catalog, TenantDatabases databases, IConfiguration configuration,
        ILogger<TenantDatabases> logger, CancellationToken ct)
    {
        var record = message.Tenant;
        try
        {
            var source = catalog.Find(record.Id) ?? throw new InvalidOperationException($"Компании {record.Id} нет в каталоге LeaseCore.");
            var target = TenantCatalog.TenantOf(record with { Database = message.Database }, configuration);
            await databases.CopySchemaAsync(source, target, ct);
            TenancyLog.RestoreSchemaPrepared(logger, record.Id, message.Database);
            return new TenantRestoreSchemaPrepared(message.RestoreId, record.Id);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            TenancyLog.RestoreSchemaFailed(logger, e, record.Id, message.Database);
            return new TenantRestoreSchemaFailed(message.RestoreId, record.Id, e.Message);
        }
    }
}

/// <summary>
/// The platform asks to prepare a company whose database and Keycloak organization it has created: the catalog and the
/// Marten stores learn about it, its schemas are created and migrated, the reference data seeded, OpenFGA's tuples written,
/// and its first administrator invited. Every step can run again; the platform's retry button sends the request again.
/// </summary>
public static class TenantProvisioningHandler
{
    public static async Task<object> Handle(
        TenantProvisioningRequested message, TenantCatalog catalog, TenantDatabases databases, TenantInitializer initializer, IMessageBus bus,
        IConfiguration configuration, ILogger<TenantDatabases> logger, CancellationToken ct)
    {
        var record = message.Tenant;
        try
        {
            if (await databases.AddAsync(TenantCatalog.TenantOf(record, configuration), TenantCatalog.StateOf(record), ct))
            {
                TenancyLog.Added(logger, record.Id, TenantStatus.Provisioning);
            }

            var tenant = catalog.Find(record.Id)!;
            await databases.PrepareAsync(tenant, ct);
            await initializer.InitializeAsync(tenant, ct);

            var admin = message.Administrator;
            await bus.InvokeForTenantAsync(
                tenant.Id, new PrepareCompanyAdministrator(admin.Email, admin.LastName, admin.FirstName, admin.MiddleName, admin.PersonnelNumber), ct);
            TenancyLog.Prepared(logger, record.Id);
            return new TenantPrepared(record.Id);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // The platform shows the step as failed with the reason and offers to repeat it.
            TenancyLog.PreparationFailed(logger, e, record.Id);
            return new TenantPreparationFailed(record.Id, e.Message);
        }
    }
}

/// <summary>
/// The platform deletes a company (docs/platform.md, «Удаление компании»): what it keeps outside its database goes (the
/// bucket, the OpenFGA store, the contract index), every <see cref="ITenantResource"/> in turn. The company is closed
/// already, nothing writes there. Runs again without harm; the platform's retry button sends the request again.
/// </summary>
public static class TenantDeletionHandler
{
    public static async Task<object> Handle(
        TenantDeletionRequested message, TenantCatalog catalog, TenantDatabases databases, IConfiguration configuration,
        ILogger<TenantDatabases> logger, CancellationToken ct)
    {
        var record = message.Tenant;
        try
        {
            // A process that never met the company (it was closed before the start) still knows where its data is.
            var tenant = catalog.Find(record.Id) ?? TenantCatalog.TenantOf(record, configuration);
            await databases.DeleteAsync(tenant, logger, ct);
            return new TenantDataDeleted(record.Id);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            TenancyLog.DeletionFailed(logger, e, record.Id);
            return new TenantDataDeletionFailed(record.Id, e.Message);
        }
    }
}

/// <summary>
/// The company moves to a cluster with places of data of its own (docs/operations.md, «Места данных»): its files and its
/// contract index follow the database, first while it works, finally while it is read-only.
/// </summary>
public static class TenantMoveDataHandler
{
    public static async Task<object> Handle(
        TenantMoveDataRequested message, TenantCatalog catalog, TenantDatabases databases, IConfiguration configuration,
        ILogger<TenantDatabases> logger, CancellationToken ct)
    {
        var record = message.Tenant;
        try
        {
            var source = catalog.Find(record.Id) ?? throw new InvalidOperationException($"Компании {record.Id} нет в каталоге LeaseCore.");
            var target = TenantCatalog.TenantOf(record with { Cluster = message.Cluster, Database = message.Database }, configuration);
            var files = await databases.CopyDataAsync(source, target, message.Final, logger, ct);
            return new TenantMoveDataCopied(message.MoveId, record.Id, message.Final, files);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            TenancyLog.DataCopyFailed(logger, e, record.Id);
            return new TenantMoveDataFailed(message.MoveId, record.Id, message.Final, e.Message);
        }
    }
}

/// <summary>
/// The company's old database on a cluster it left is dropped: the copies of its files and index at that cluster's places
/// of data go too, unless the company still uses those places. A deleted company has none left to keep.
/// </summary>
public static class TenantSiteCleanupHandler
{
    public static async Task Handle(
        TenantSiteCleanupRequested message, TenantCatalog catalog, TenantDatabases databases, IConfiguration configuration,
        ILogger<TenantDatabases> logger, CancellationToken ct)
    {
        var (storage, search) = DataSites.Of(configuration, message.Cluster);
        var left = new LeaseCoreTenant
        {
            Id = message.TenantId,
            Identifier = message.TenantId,
            Name = message.TenantId,
            ConnectionString = string.Empty,
            Bucket = message.Bucket,
            Storage = storage,
            Search = search,
        };
        var current = catalog.Find(message.TenantId);
        if (current is null)
        {
            await databases.DeleteAsync(left, logger, ct);
            return;
        }

        await databases.CleanUpSiteAsync(current, left, logger, ct);
    }
}
