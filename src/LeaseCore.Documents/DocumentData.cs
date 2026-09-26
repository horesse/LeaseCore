namespace LeaseCore.Documents;

/// <summary>
/// DOC-2: the values a document is rendered with. <see cref="Values"/> holds the text tags by code,
/// <see cref="Qr"/> the payload of each QR tag, <see cref="Arrays"/> the rows of each table by the prefix of its
/// element tags (<c>item</c> → one dictionary per item, keyed by the full tag code <c>item.cost</c>).
/// </summary>
public sealed class DocumentData
{
    public Dictionary<string, string?> Values { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, string> Qr { get; } = new(StringComparer.Ordinal);

    public Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string?>>> Arrays { get; } = new(StringComparer.Ordinal);
}
