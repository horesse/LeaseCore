using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Payments;

namespace LeaseCore.Parties.Domain;

/// <summary>
/// ORG-16: the unit's own payment methods. A unit without them takes those of its nearest ancestor that has them
/// (<see cref="UnitPaymentInheritance"/>); own settings replace the inherited ones wholesale, so a branch cannot keep
/// somebody else's account by accident.
/// </summary>
public sealed class UnitPaymentSettings
{
    private UnitPaymentSettings()
    {
    }

    public long UnitId { get; private set; }

    /// <summary>Who receives the money: the company, or the branch when it has its own balance.</summary>
    public string Recipient { get; private set; } = null!;

    public string RecipientUnp { get; private set; } = null!;

    /// <summary>The purpose the client writes, with tags (<see cref="PaymentPurpose"/>).</summary>
    public string PurposeTemplate { get; private set; } = null!;

    public List<PaymentMethod> Methods { get; private set; } = [];

    public static UnitPaymentSettings Create(long unitId, string recipient, string recipientUnp, string purposeTemplate, IReadOnlyList<PaymentMethod> methods)
    {
        var settings = new UnitPaymentSettings { UnitId = unitId };
        settings.Change(recipient, recipientUnp, purposeTemplate, methods);
        return settings;
    }

    public void Change(string recipient, string recipientUnp, string purposeTemplate, IReadOnlyList<PaymentMethod> methods)
    {
        ArgumentNullException.ThrowIfNull(methods);
        var normalized = methods.Select(m => m.Normalize()).ToList();
        var errors = PaymentMethodRules.Check(normalized, "methods");
        if (normalized.Count == 0)
        {
            errors["methods"] = ["Добавьте хотя бы один способ оплаты или выберите «Как у вышестоящего»."];
        }

        if (string.IsNullOrWhiteSpace(recipient) || recipient.Trim().Length > 400)
        {
            errors["recipient"] = ["Укажите получателя платежа, до 400 символов."];
        }

        var unp = recipientUnp?.Trim().ToUpperInvariant() ?? "";
        if (!Unp.IsValid(unp))
        {
            errors["recipientUnp"] = ["УНП получателя: 9 цифр или латинских заглавных букв."];
        }

        if (PaymentPurpose.Check(purposeTemplate) is { Count: > 0 } purpose)
        {
            errors["purposeTemplate"] = [.. purpose];
        }

        if (errors.Count > 0)
        {
            throw new DomainValidationException("Способы оплаты не сохранены: проверьте поля.", errors);
        }

        Recipient = recipient.Trim();
        RecipientUnp = unp;
        PurposeTemplate = purposeTemplate.Trim();
        Methods = normalized;
    }
}

/// <summary>ORG-16: whose payment settings a unit uses.</summary>
public static class UnitPaymentInheritance
{
    /// <summary>
    /// The nearest of <paramref name="configured"/> paths that is <paramref name="path"/> itself or its ancestor in the
    /// ltree; <c>null</c> when no unit up to the root has settings.
    /// </summary>
    public static string? Source(string path, IEnumerable<string> configured)
    {
        ArgumentNullException.ThrowIfNull(configured);
        return configured
            .Where(p => p == path || path.StartsWith(p + ".", StringComparison.Ordinal))
            .MaxBy(p => p.Length);
    }
}
