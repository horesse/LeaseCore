using LeaseCore.SharedKernel.Messaging;

namespace LeaseCore.Platform.Contracts;

/// <summary>
/// What a plan limits (docs/platform.md, «Квоты»): LeaseCore measures each one in its company and reports it
/// (<see cref="TenantUsageReported"/>), the platform bills the overage and warns at 80% and 95%.
/// </summary>
public static class QuotaResources
{
    /// <summary>Employees with an account (not dismissed).</summary>
    public const string Users = "users";

    /// <summary>Accounts of clients and partners in the portals.</summary>
    public const string PortalAccounts = "portal-accounts";

    /// <summary>Bytes of the company's files: scans, attachments, printed documents.</summary>
    public const string Storage = "storage";

    /// <summary>Bytes of the company's database, its data and history.</summary>
    public const string Database = "database";

    /// <summary>Contracts in force: signed and active.</summary>
    public const string ActiveContracts = "active-contracts";

    /// <summary>Letters sent to clients in the calendar month.</summary>
    public const string Emails = "emails";

    /// <summary>Documents printed from contracts in the calendar month.</summary>
    public const string Prints = "prints";

    /// <summary>Calls of the open API in a day.</summary>
    public const string ApiCalls = "api-calls";

    /// <summary>Every resource, in the order of the screens.</summary>
    public static IReadOnlyList<string> All { get; } = [Users, PortalAccounts, Storage, Database, ActiveContracts, Emails, Prints, ApiCalls];

    /// <summary>Counted per calendar month, from zero on the first day.</summary>
    public static bool Monthly(string resource) => resource is Emails or Prints;
}

/// <summary>What happens when a company reaches a limit.</summary>
public static class QuotaKinds
{
    /// <summary>Creating more is refused at the limit.</summary>
    public const string Hard = "hard";

    /// <summary>10% more is allowed, then refused.</summary>
    public const string Soft = "soft";

    /// <summary>Works on; what is over the limit is billed.</summary>
    public const string Overage = "overage";

    /// <summary>Requests over the limit wait for the next day.</summary>
    public const string Rate = "rate";

    public static IReadOnlyList<string> All { get; } = [Hard, Soft, Overage, Rate];

    /// <summary>How much a company may have before it is refused, or <see langword="null"/> when it is never refused.</summary>
    public static long? Ceiling(string kind, long limit) => kind switch
    {
        Hard or Rate => limit,
        Soft => limit + (long)Math.Ceiling(limit * 0.1m),
        _ => null,
    };
}

/// <summary>A limit of the company's plan.</summary>
/// <param name="Resource">One of <see cref="QuotaResources"/>.</param>
/// <param name="Limit">The limit, in the resource's unit (bytes for storage and database).</param>
/// <param name="Kind">One of <see cref="QuotaKinds"/>.</param>
public sealed record TenantQuota(string Resource, long Limit, string Kind);

/// <summary>The invoice that holds the company in the grace period, suspended or closed: its owner sees it (X2).</summary>
/// <param name="Number">The invoice's number, «СЧ-2026-0398».</param>
/// <param name="Total">The amount to pay, VAT included, BYN.</param>
/// <param name="DueOn">The day it was due.</param>
public sealed record UnpaidInvoice(string Number, decimal Total, DateOnly DueOn);

/// <summary>
/// LeaseCore measured what a company uses (<see cref="QuotaResources"/>): the platform keeps the last measurement of every
/// month, bills the overage from it and warns at 80% and 95%.
/// </summary>
/// <param name="TenantId">The company.</param>
/// <param name="MeasuredAt">When.</param>
/// <param name="Month">The calendar month of the company's time zone the monthly counters are of, <c>yyyy-MM</c>.</param>
/// <param name="Usage">Every resource LeaseCore measures and its value.</param>
public sealed record TenantUsageReported(string TenantId, DateTimeOffset MeasuredAt, string Month, IReadOnlyDictionary<string, long> Usage) : IIntegrationEvent;
