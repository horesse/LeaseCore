using System.Globalization;
using LeaseCore.Products.Contracts;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Products.Domain;

public enum ProductVersionStatus
{
    Draft = 1,
    Published,
    Archived,
}

/// <summary>
/// PRD-4: a version of a product, draft → published → archived. A published version never changes its content
/// and has a validity period <c>[ValidFrom, ValidTo)</c>; the periods of a product's published versions do not
/// overlap. Publishing a version closes the open period of the previous one on the new start date, so
/// applications created earlier stay on the previous version (APP-1).
/// </summary>
public sealed class ProductVersion
{
    private ProductVersion()
    {
    }

    public long Id { get; private set; }

    public long ProductId { get; private set; }

    public int Number { get; private set; }

    public ProductVersionStatus Status { get; private set; }

    public DateOnly? ValidFrom { get; private set; }

    /// <summary>Exclusive end of the period, <c>null</c> while open.</summary>
    public DateOnly? ValidTo { get; private set; }

    public DateTimeOffset? PublishedAt { get; private set; }

    public ProductTerms Terms { get; private set; } = new();

    public ApplicationForm Form { get; private set; } = new();

    public List<EligibilityRule> Rules { get; private set; } = [];

    /// <summary>A new draft: empty for a new product, otherwise a copy of <paramref name="source"/>.</summary>
    public static ProductVersion Draft(Product product, int number, ProductVersion? source) => new()
    {
        ProductId = product.Id,
        Number = number,
        Status = ProductVersionStatus.Draft,
        Terms = source?.Terms ?? new ProductTerms(),
        Form = source?.Form ?? new ApplicationForm(),
        Rules = source is null ? [] : [.. source.Rules],
    };

    public void Save(ProductTerms terms, ApplicationForm form, IReadOnlyList<EligibilityRule> rules)
    {
        EnsureDraft();
        Terms = terms;
        Form = form with { Options = form.Options ?? new ApplicationFormOptions() };
        Rules = [.. rules];
    }

    /// <summary>
    /// Publishes the draft for <c>[validFrom, validTo)</c>. <paramref name="published"/> are the other published
    /// versions of the product: none may start on or after <paramref name="validFrom"/>, and the latest earlier one
    /// is closed on <paramref name="validFrom"/>. Formula and reference checks (FRM-4) run before this call.
    /// </summary>
    public void Publish(DateOnly validFrom, DateOnly? validTo, IReadOnlyList<ProductVersion> published, DateTimeOffset now)
    {
        EnsureDraft();
        if (validTo is { } end && end <= validFrom)
        {
            throw new DomainException("Дата окончания действия должна быть позже даты начала.");
        }

        var others = published.Where(v => v.Status == ProductVersionStatus.Published && v.Id != Id).ToList();
        if (others.FirstOrDefault(v => v.ValidFrom >= validFrom) is { } later)
        {
            throw new ConflictException(
                $"Период пересекается с версией {later.Number}, которая действует с {Format(later.ValidFrom!.Value)}. " +
                "Новая версия может начинать действовать только позже всех опубликованных.");
        }

        var previous = others.MaxBy(v => v.ValidFrom);
        if (previous is not null && (previous.ValidTo is null || previous.ValidTo > validFrom))
        {
            previous.ValidTo = validFrom;
        }

        ValidFrom = validFrom;
        ValidTo = validTo;
        Status = ProductVersionStatus.Published;
        PublishedAt = now;
    }

    /// <summary>
    /// Only a draft can be deleted (вне ТЗ): no application refers to it. A published version stays for the applications
    /// made on it; it is closed by the next version or archived.
    /// </summary>
    public void EnsureDeletable()
    {
        if (Status != ProductVersionStatus.Draft)
        {
            throw new ConflictException($"Версия {Number} опубликована, её нельзя удалить: по ней могут быть заявления. Переведите её в архив.");
        }
    }

    /// <summary>An archived version is no longer offered for new applications; existing ones keep it.</summary>
    public void Archive()
    {
        if (Status != ProductVersionStatus.Published)
        {
            throw new DomainException("В архив переводится только опубликованная версия.");
        }

        Status = ProductVersionStatus.Archived;
    }

    public bool IsActiveOn(DateOnly date) =>
        Status == ProductVersionStatus.Published && ValidFrom <= date && (ValidTo is null || date < ValidTo);

    private void EnsureDraft()
    {
        if (Status != ProductVersionStatus.Draft)
        {
            throw new ConflictException($"Версия {Number} опубликована и не меняется. Создайте новую версию.");
        }
    }

    private static string Format(DateOnly date) => date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
}
