namespace LeaseCore.SharedKernel.Masking;

/// <summary>How much of a sensitive value a caller without <c>party.pii</c> still sees (ORG-9).</summary>
public enum MaskMode
{
    /// <summary>The first and last two characters: «МР *****12». Enough to tell documents apart, not to use one.</summary>
    Partial = 1,

    /// <summary>Nothing: «***».</summary>
    Full,
}

/// <summary>
/// ORG-9: a field classified <c>Sensitive</c> (document, birth date, residence address, phone, e-mail, bank accounts,
/// compliance status). The API serializes it masked for a caller without <c>party.pii</c> in the record's unit; the
/// frontend never masks.
/// </summary>
[AttributeUsage(AttributeTargets.Property, Inherited = true)]
public sealed class SensitiveAttribute(MaskMode mode = MaskMode.Partial) : Attribute
{
    public MaskMode Mode { get; } = mode;

    /// <summary>Name of a <see cref="bool"/> property of the same object: the field is sensitive only when it is true.</summary>
    public string? When { get; init; }
}

/// <summary>ORG-9: the masks themselves, the same wherever a value is hidden.</summary>
public static class Mask
{
    /// <summary>A value hidden entirely. A save that sends it back keeps the stored value.</summary>
    public const string Hidden = "***";

    public static string Apply(string value, MaskMode mode)
    {
        ArgumentNullException.ThrowIfNull(value);
        var trimmed = value.Trim();
        return mode == MaskMode.Full || trimmed.Length < 6
            ? Hidden
            : $"{trimmed[..2]} *****{trimmed[^2..]}";
    }
}

/// <summary>
/// ORG-9: an answer object of one unit: the sensitive fields within it are unmasked for a caller who holds
/// <c>party.pii</c> in <see cref="OwnerUnitPath"/>.
/// </summary>
public interface IUnitOwned
{
    string OwnerUnitPath { get; }
}
