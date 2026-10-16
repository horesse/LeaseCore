using Wolverine.Persistence.Durability;
using Wolverine.Runtime;

namespace LeaseCore.Infrastructure.Tenancy;

/// <summary>
/// Wolverine's inbox and outbox in a company's database (schema <c>wolverine</c>): Wolverine finds a new company in the
/// catalog by itself; a move to another database needs its tables there before the rows are copied.
/// </summary>
internal sealed class MessageStoreTenants(IWolverineRuntime runtime) : ITenantResource
{
    public Task RegisterAsync(LeaseCoreTenant tenant, CancellationToken ct) => Task.CompletedTask;

    public Task PrepareAsync(LeaseCoreTenant tenant, CancellationToken ct) => Task.CompletedTask;

    public async Task CopySchemaAsync(LeaseCoreTenant source, string target, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (runtime.Storage is not MultiTenantedMessageStore stores)
        {
            throw new InvalidOperationException("Wolverine's message store has no database per tenant.");
        }

        if (await stores.Source.FindAsync(source.Id) is not Weasel.Core.Migrations.IDatabase database)
        {
            throw new InvalidOperationException($"Wolverine's store of {source.Id} does not describe its tables.");
        }

        await SchemaObjects.ApplyAsync(target, database.AllObjects(), ct);
    }
}
