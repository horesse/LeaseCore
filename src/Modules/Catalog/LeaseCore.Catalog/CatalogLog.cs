using Microsoft.Extensions.Logging;

namespace LeaseCore.Catalog;

/// <summary>Business events of the module: a new asset schema that applications fill in from now on.</summary>
internal static partial class CatalogLog
{
    [LoggerMessage(EventId = 7001, Level = LogLevel.Information, Message = "Asset type {Code} ({AssetTypeId}): schema version {Version} published")]
    public static partial void SchemaPublished(ILogger logger, string code, long assetTypeId, int version);
}
