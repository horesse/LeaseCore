using Microsoft.Extensions.Logging;

namespace LeaseCore.Infrastructure.Tenancy;

/// <summary>What happens to the companies of the catalog (docs/logging.md): ids only.</summary>
public static partial class TenancyLog
{
    [LoggerMessage(EventId = 9101, Level = LogLevel.Information, Message = "Tenant {Tenant} added to the catalog ({Status})")]
    public static partial void Added(ILogger logger, string tenant, TenantStatus status);

    [LoggerMessage(EventId = 9102, Level = LogLevel.Information, Message = "Tenant {Tenant} changed: {Status}, {Features} functions")]
    public static partial void Changed(ILogger logger, string tenant, TenantStatus status, int features);

    [LoggerMessage(EventId = 9103, Level = LogLevel.Information, Message = "Tenant {Tenant} prepared")]
    public static partial void Prepared(ILogger logger, string tenant);

    [LoggerMessage(EventId = 9104, Level = LogLevel.Error, Message = "Tenant {Tenant} could not be prepared")]
    public static partial void PreparationFailed(ILogger logger, Exception exception, string tenant);

    [LoggerMessage(EventId = 9105, Level = LogLevel.Information, Message = "Tenant {Tenant}: schema created in {Database} on {Cluster} for the move")]
    public static partial void MoveSchemaPrepared(ILogger logger, string tenant, string cluster, string database);

    [LoggerMessage(EventId = 9106, Level = LogLevel.Error, Message = "Tenant {Tenant}: the schema for the move to {Cluster} could not be created")]
    public static partial void MoveSchemaFailed(ILogger logger, Exception exception, string tenant, string cluster);

    [LoggerMessage(EventId = 9107, Level = LogLevel.Warning, Message = "Tenant {Tenant} moved to {Database} on {Cluster}; the process restarts: {Restarts}")]
    public static partial void Moved(ILogger logger, string tenant, string cluster, string database, bool restarts);

    [LoggerMessage(EventId = 9108, Level = LogLevel.Information, Message = "Tenant {Tenant}: schema of the restored database {Database} brought to this version")]
    public static partial void RestoreSchemaPrepared(ILogger logger, string tenant, string database);

    [LoggerMessage(EventId = 9109, Level = LogLevel.Error, Message = "Tenant {Tenant}: the schema of the restored database {Database} could not be updated")]
    public static partial void RestoreSchemaFailed(ILogger logger, Exception exception, string tenant, string database);

    [LoggerMessage(EventId = 9110, Level = LogLevel.Warning, Message = "Tenant {Tenant} deleted by the platform; the process restarts: {Restarts}")]
    public static partial void Deleted(ILogger logger, string tenant, bool restarts);

    [LoggerMessage(EventId = 9111, Level = LogLevel.Information, Message = "Tenant {Tenant}: {Resource} deleted")]
    public static partial void ResourceDeleted(ILogger logger, string tenant, string resource);

    [LoggerMessage(EventId = 9112, Level = LogLevel.Error, Message = "Tenant {Tenant}: its data could not be deleted")]
    public static partial void DeletionFailed(ILogger logger, Exception exception, string tenant);

    [LoggerMessage(EventId = 9113, Level = LogLevel.Information, Message = "Tenant {Tenant}: {Resource} copied {Count} items to the move's target (final: {Final})")]
    public static partial void ResourceCopied(ILogger logger, string tenant, string resource, int count, bool final);

    [LoggerMessage(EventId = 9114, Level = LogLevel.Error, Message = "Tenant {Tenant}: its files or index could not be copied to the move's target")]
    public static partial void DataCopyFailed(ILogger logger, Exception exception, string tenant);

    [LoggerMessage(EventId = 9115, Level = LogLevel.Information, Message = "Tenant {Tenant}: {Resource} cleaned at the place it left")]
    public static partial void SiteCleaned(ILogger logger, string tenant, string resource);
}
