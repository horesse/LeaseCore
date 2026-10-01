using LeaseCore.SharedKernel.Payments;

namespace LeaseCore.Parties.Contracts;

/// <summary>
/// ORG-16: query (Wolverine mediator) for the payment settings that apply to the unit at <paramref name="UnitPath"/>:
/// its own, else those of its nearest ancestor that has them. The org tree is shared, so anyone may ask.
/// </summary>
public sealed record GetUnitPaymentSettings(string UnitPath);

/// <param name="SourceUnitId">The unit whose settings apply; <c>null</c> when no unit up to the root has any.</param>
/// <param name="PurposeTemplate">The purpose with tags; the default one when there are no settings.</param>
public sealed record UnitPaymentSettingsResult(
    long? SourceUnitId,
    string? SourceUnitName,
    string? Recipient,
    string? RecipientUnp,
    string PurposeTemplate,
    IReadOnlyList<PaymentMethod> Methods);
