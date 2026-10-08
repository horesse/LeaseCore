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
}
