using Microsoft.Extensions.Logging;

namespace LeaseCore.Products;

/// <summary>Business events of the module: a product version that starts or stops being offered.</summary>
internal static partial class ProductsLog
{
    [LoggerMessage(EventId = 6001, Level = LogLevel.Information, Message = "Product {ProductId}: version {Version} published, valid {ValidFrom} to {ValidTo}")]
    public static partial void Published(ILogger logger, long productId, int version, DateOnly validFrom, DateOnly? validTo);

    [LoggerMessage(EventId = 6002, Level = LogLevel.Information, Message = "Product {ProductId}: version {Version} archived")]
    public static partial void Archived(ILogger logger, long productId, int version);

    [LoggerMessage(EventId = 6003, Level = LogLevel.Information, Message = "Product {ProductId}: payment methods changed, {Disabled} uses off, {Extras} own, foreign currency {ForeignCurrency}")]
    public static partial void PaymentChanged(ILogger logger, long productId, int disabled, int extras, string foreignCurrency);
}
