using LeaseCore.Informing.Contracts;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Informing.Domain;

/// <summary>How a letter leaves: at once, or with the next batch of the day (<see cref="InformingSettings.BatchTimes"/>).</summary>
public enum DeliveryMode
{
    /// <summary>«Срочно»: the letter goes as soon as its time comes.</summary>
    Urgent = 1,

    /// <summary>«Пакетом»: the letter waits for the next batch window.</summary>
    Batch,
}

/// <summary>A line of the condition builder: a field of the event's catalog, an operator and a value.</summary>
/// <param name="Op"><c>eq</c>, <c>ne</c>, <c>gt</c>, <c>ge</c>, <c>lt</c> or <c>le</c>.</param>
/// <param name="Value">Invariant text: <c>1000.50</c>, <c>true</c>, <c>Active</c>.</param>
public sealed record ConditionRow(string Field, string Op, string Value);

/// <summary>What a letter attaches.</summary>
public enum AttachmentKind
{
    /// <summary>The contract, printed from its first revision (DOC-1).</summary>
    Contract = 1,

    /// <summary>The latest supplementary agreement.</summary>
    SupplementaryAgreement,

    /// <summary>The payment schedule of the latest revision.</summary>
    Schedule,

    /// <summary>PAY-11: the reconciliation act from the signing date to the day of sending.</summary>
    ReconciliationAct,

    /// <summary>A file uploaded once and attached as is (<see cref="AttachmentFile"/>).</summary>
    File,
}

public enum AttachmentFormat
{
    Docx = 1,
    Pdf,
}

/// <param name="FileId">For <see cref="AttachmentKind.File"/>: the uploaded file.</param>
public sealed record AttachmentSpec(AttachmentKind Kind, AttachmentFormat Format, long? FileId);

/// <summary>
/// A subscription to an event of a contract: when a letter goes to the client (the event, a shift in days for a dated
/// event, the delivery mode), on which condition, for which products, with which template and attachments, and whether it
/// repeats. Shared by the whole company; an administrator keeps them.
/// </summary>
public sealed class Subscription
{
    public const int NameMaxLength = 200;

    private Subscription()
    {
    }

    public long Id { get; private set; }

    public string Name { get; private set; } = null!;

    public InformingEvent Event { get; private set; }

    public bool Enabled { get; private set; }

    /// <summary>For a dated event: days from the event date, negative before it («за 1 день» is -1); 0 for an instant event.</summary>
    public int OffsetDays { get; private set; }

    /// <summary>A send date on a day off moves to the working day before it (REF calendar).</summary>
    public bool WorkingDaysOnly { get; private set; }

    public DeliveryMode Mode { get; private set; }

    /// <summary>The products whose contracts the subscription is for; empty means every product.</summary>
    public long[] ProductIds { get; private set; } = [];

    /// <summary>Products a subscription for every product is switched off for, from the product's page.</summary>
    public long[] ExcludedProductIds { get; private set; } = [];

    public List<ConditionRow> Conditions { get; private set; } = [];

    /// <summary>A condition written by hand (NCalc, the formula engine of the products); replaces <see cref="Conditions"/> when set.</summary>
    public string? Formula { get; private set; }

    public long TemplateId { get; private set; }

    public List<AttachmentSpec> Attachments { get; private set; } = [];

    /// <summary>A dated event after its date: the letter repeats every this many days while the condition holds.</summary>
    public int? RepeatEveryDays { get; private set; }

    /// <summary>How many repeats at most, the first letter not counted.</summary>
    public int? RepeatTimes { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public string? UpdatedByName { get; private set; }

    public int Version { get; private set; }

    public static Subscription Create(SubscriptionDraft draft, string? by, DateTimeOffset now)
    {
        var subscription = new Subscription { CreatedAt = now };
        subscription.Update(draft, by, now);
        return subscription;
    }

    public void Update(SubscriptionDraft draft, string? by, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(draft);
        Name = draft.Name.Trim();
        Event = draft.Event;
        Enabled = draft.Enabled;
        OffsetDays = draft.OffsetDays;
        WorkingDaysOnly = draft.WorkingDaysOnly;
        Mode = draft.Mode;
        ProductIds = [.. draft.ProductIds.Distinct().Order()];
        ExcludedProductIds = [.. ExcludedProductIds.Where(id => ProductIds.Length == 0 || ProductIds.Contains(id))];
        Conditions = [.. draft.Conditions];
        Formula = string.IsNullOrWhiteSpace(draft.Formula) ? null : draft.Formula.Trim();
        TemplateId = draft.TemplateId;
        Attachments = [.. draft.Attachments];
        RepeatEveryDays = draft.RepeatEveryDays;
        RepeatTimes = draft.RepeatEveryDays is null ? null : draft.RepeatTimes;
        UpdatedAt = now;
        UpdatedByName = by;
        Version++;
    }

    /// <summary>Design I1: the switch in the row of the list, without opening the subscription.</summary>
    public void SetEnabled(bool enabled, string? by, DateTimeOffset now)
    {
        if (Enabled == enabled)
        {
            return;
        }

        Enabled = enabled;
        UpdatedAt = now;
        UpdatedByName = by;
        Version++;
    }

    public void EnsureVersion(int expected)
    {
        if (expected != Version)
        {
            throw new ConflictException($"Подписку «{Name}» уже изменили. Обновите страницу.");
        }
    }

    /// <summary>Is the subscription for a contract of <paramref name="productId"/> now.</summary>
    public bool CoversProduct(long productId) =>
        (ProductIds.Length == 0 || ProductIds.Contains(productId)) && !ExcludedProductIds.Contains(productId);

    /// <summary>Switches a subscription off or on for one product from the product's page.</summary>
    public void SetForProduct(long productId, bool enabled, string? by, DateTimeOffset now)
    {
        if (ProductIds.Length > 0)
        {
            if (!ProductIds.Contains(productId))
            {
                throw new DomainException($"Подписка «{Name}» не привязана к этому продукту.");
            }

            if (!enabled)
            {
                ProductIds = [.. ProductIds.Where(id => id != productId)];
                if (ProductIds.Length == 0)
                {
                    // An empty list means every product: a subscription left with no product is switched off instead.
                    ProductIds = [productId];
                    ExcludedProductIds = [productId];
                }
            }
            else
            {
                ExcludedProductIds = [.. ExcludedProductIds.Where(id => id != productId)];
            }
        }
        else
        {
            ExcludedProductIds = enabled
                ? [.. ExcludedProductIds.Where(id => id != productId)]
                : [.. ExcludedProductIds.Append(productId).Distinct().Order()];
        }

        UpdatedAt = now;
        UpdatedByName = by;
        Version++;
    }

    /// <summary>Adds the product to a subscription bound to some products (from the product's page).</summary>
    public void BindProduct(long productId, string? by, DateTimeOffset now)
    {
        if (ProductIds.Length == 0)
        {
            ExcludedProductIds = [.. ExcludedProductIds.Where(id => id != productId)];
        }
        else
        {
            ProductIds = [.. ProductIds.Append(productId).Distinct().Order()];
            ExcludedProductIds = [.. ExcludedProductIds.Where(id => id != productId)];
        }

        UpdatedAt = now;
        UpdatedByName = by;
        Version++;
    }
}

/// <summary>What the subscription form sends.</summary>
public sealed record SubscriptionDraft(
    string Name,
    InformingEvent Event,
    bool Enabled,
    int OffsetDays,
    bool WorkingDaysOnly,
    DeliveryMode Mode,
    IReadOnlyList<long> ProductIds,
    IReadOnlyList<ConditionRow> Conditions,
    string? Formula,
    long TemplateId,
    IReadOnlyList<AttachmentSpec> Attachments,
    int? RepeatEveryDays,
    int? RepeatTimes);
