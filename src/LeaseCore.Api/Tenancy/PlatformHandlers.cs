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
    public static async Task Handle(
        TenantChanged message, TenantCatalog catalog, TenantDatabases databases, IConfiguration configuration, ILogger<TenantDatabases> logger,
        CancellationToken ct)
    {
        var record = message.Tenant;
        var state = TenantCatalog.StateOf(record);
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
